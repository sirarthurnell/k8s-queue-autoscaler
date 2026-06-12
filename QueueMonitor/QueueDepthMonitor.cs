using Azure.Storage.Queues;
using k8s;
using k8s.Models;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace QueueMonitor;

public class QueueDepthMonitor
{
    private readonly ILogger _logger;

    public QueueDepthMonitor(ILoggerFactory loggerFactory)
    {
        // El logger se inyecta por el contenedor de DI del isolated worker.
        _logger = loggerFactory.CreateLogger<QueueDepthMonitor>();
    }

    [Function("QueueDepthMonitor")]
    public async Task Run([TimerTrigger("*/10 * * * * *")] TimerInfo timer)
    {
        // ---------- MEDIR (sensor del Día 3) ----------
        string connectionString =
            Environment.GetEnvironmentVariable("AZURITE_CONNECTION")!;

        const string queueName = "facturas";

        var options = new QueueClientOptions(QueueClientOptions.ServiceVersion.V2025_11_05);
        var queueClient = new QueueClient(connectionString, queueName, options);
        await queueClient.CreateIfNotExistsAsync();

        var properties = await queueClient.GetPropertiesAsync();
        int depth = properties.Value.ApproximateMessagesCount;

        // ---------- DECIDIR (tu lógica, intacta) ----------
        int messagesPerReplica = Environment.GetEnvironmentVariable("MESSAGES_PER_REPLICA").ToIntOrDefault(5);
        int maxQueueDepth = Environment.GetEnvironmentVariable("MAX_QUEUE_DEPTH").ToIntOrDefault(100);
        int minReplicas = Environment.GetEnvironmentVariable("MIN_REPLICAS").ToIntOrDefault(1);
        int maxReplicas = Environment.GetEnvironmentVariable("MAX_REPLICAS").ToIntOrDefault(10);

        int requiredReplicas = Math.Clamp((int)Math.Ceiling((double)depth / messagesPerReplica), minReplicas, maxReplicas);

        if (depth > maxQueueDepth)
        {
            _logger.LogWarning(
                "[monitor] ¡Alerta! Profundidad de la cola '{Queue}' ha superado el umbral de {MaxDepth} mensajes: {Depth} mensajes, replicas necesarias: {Replicas}",
                queueName, maxQueueDepth, depth, requiredReplicas);
        }
        else
        {
            _logger.LogInformation(
                "[monitor] Profundidad de la cola '{Queue}': {Depth} mensajes, replicas necesarias: {Replicas}",
                queueName, depth, requiredReplicas);
        }

        // ---------- ACTUAR (lo nuevo de hoy) ----------
        string deploymentName = Environment.GetEnvironmentVariable("WORKER_DEPLOYMENT") ?? "queue-worker";
        string ns = Environment.GetEnvironmentVariable("WORKER_NAMESPACE") ?? "default";

        // Cliente leyendo el kubeconfig (mismas credenciales que tu kubectl).
        // Es la topología "actuador fuera del clúster": igual que tu autoscaler real.
        var config = KubernetesClientConfiguration.BuildConfigFromConfigFile();
        var k8sClient = new Kubernetes(config);

        // Leo el estado REAL: ¿cuántas réplicas tiene ahora el Deployment?
        // Voy al subrecurso "scale", lo mismo que toca "kubectl scale".
        var scale = await k8sClient.AppsV1.ReadNamespacedDeploymentScaleAsync(deploymentName, ns);
        int currentReplicas = scale.Spec.Replicas ?? 0;

        // RECONCILIAR: solo actúo si real != deseado (estado deseado vs. real).
        if (currentReplicas == requiredReplicas)
        {
            _logger.LogInformation(
                "[autoscaler] réplicas={Current} ya coincide con deseadas={Desired} → sin cambios",
                currentReplicas, requiredReplicas);
            return;
        }

        // Parcheo /spec/replicas en el subrecurso scale (JSON Patch).
        var patch = new V1Patch(
            $"[{{\"op\":\"replace\",\"path\":\"/spec/replicas\",\"value\":{requiredReplicas}}}]",
            V1Patch.PatchType.JsonPatch);

        await k8sClient.AppsV1.PatchNamespacedDeploymentScaleAsync(patch, deploymentName, ns);

        _logger.LogWarning(
            "[autoscaler] ESCALANDO {Current} → {Desired} réplicas (profundidad={Depth})",
            currentReplicas, requiredReplicas, depth);
    }
}