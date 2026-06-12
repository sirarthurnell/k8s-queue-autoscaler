using Azure.Storage.Queues;
using k8s;
using k8s.Models;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace QueueMonitor;

public class QueueDepthMonitor
{
    private readonly ILogger _logger;
    private readonly TickHistory _tickHistory = new();

    public QueueDepthMonitor(ILoggerFactory loggerFactory)
    {
        // Use function-host DI logger.
        _logger = loggerFactory.CreateLogger<QueueDepthMonitor>();
    }

    [Function("QueueDepthMonitor")]
    public async Task Run([TimerTrigger("*/10 * * * * *")] TimerInfo timer)
    {
        // Measure queue depth.
        string connectionString =
            Environment.GetEnvironmentVariable("AZURITE_CONNECTION")!;

        const string queueName = "facturas";

        var options = new QueueClientOptions(QueueClientOptions.ServiceVersion.V2025_11_05);
        var queueClient = new QueueClient(connectionString, queueName, options);
        await queueClient.CreateIfNotExistsAsync();

        var properties = await queueClient.GetPropertiesAsync();
        int depth = properties.Value.ApproximateMessagesCount;

        // Compute desired replica count from depth and limits.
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

        // Reconcile Deployment replicas.
        string deploymentName = Environment.GetEnvironmentVariable("WORKER_DEPLOYMENT") ?? "queue-worker";
        string ns = Environment.GetEnvironmentVariable("WORKER_NAMESPACE") ?? "default";

        // Use local kubeconfig credentials (same context as kubectl).
        var config = KubernetesClientConfiguration.BuildConfigFromConfigFile();
        var k8sClient = new Kubernetes(config);

        // Read current replicas from the scale subresource.
        var scale = await k8sClient.AppsV1.ReadNamespacedDeploymentScaleAsync(deploymentName, ns);
        int currentReplicas = scale.Spec.Replicas ?? 0;

        // No-op when current and desired state already match.
        if (currentReplicas == requiredReplicas)
        {
            _logger.LogInformation(
                "[autoscaler] réplicas={Current} ya coincide con deseadas={Desired} → sin cambios",
                currentReplicas, requiredReplicas);
            return;
        }

        if (!_tickHistory.MustRescale(currentReplicas, requiredReplicas))
        {
            _logger.LogInformation(
                "[autoscaler] requerido={Desired} réplicas, pero esperando confirmación de tendencia antes de escalar (actual={Current})",
                requiredReplicas, currentReplicas);
            return;
        }

        // Patch the target replica count on the scale subresource.
        var patch = new V1Patch(
            $"[{{\"op\":\"replace\",\"path\":\"/spec/replicas\",\"value\":{requiredReplicas}}}]",
            V1Patch.PatchType.JsonPatch);

        await k8sClient.AppsV1.PatchNamespacedDeploymentScaleAsync(patch, deploymentName, ns);

        _logger.LogWarning(
            "[autoscaler] ESCALANDO {Current} → {Desired} réplicas (profundidad={Depth})",
            currentReplicas, requiredReplicas, depth);
    }
}


public class TickHistory
{
    private readonly int _scaleDownConfirmationTicks;
    private int? _lastDesiredReplicas;
    private int _sameScaleDownSuggestionCount;

    public TickHistory(int scaleDownConfirmationTicks = 5)
    {
        _scaleDownConfirmationTicks = scaleDownConfirmationTicks;
    }

    public bool MustRescale(int currentReplicas, int desiredReplicas)
    {
        // Scale up immediately.
        if (desiredReplicas > currentReplicas)
        {
            Reset(desiredReplicas);
            return true;
        }

        // No change needed.
        if (desiredReplicas == currentReplicas)
        {
            Reset(desiredReplicas);
            return false;
        }

        // Scale down only after N consecutive equal recommendations.
        if (_lastDesiredReplicas == desiredReplicas)
        {
            _sameScaleDownSuggestionCount++;
        }
        else
        {
            _lastDesiredReplicas = desiredReplicas;
            _sameScaleDownSuggestionCount = 1;
        }

        return _sameScaleDownSuggestionCount >= _scaleDownConfirmationTicks;
    }

    private void Reset(int desiredReplicas)
    {
        _lastDesiredReplicas = desiredReplicas;
        _sameScaleDownSuggestionCount = 0;
    }

    public void Clear()
    {
        _lastDesiredReplicas = null;
        _sameScaleDownSuggestionCount = 0;
    }
}