using Azure.Storage.Queues;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace QueueMonitor;

public class QueueDepthMonitor
{
    private readonly ILogger _logger;

    public QueueDepthMonitor(ILoggerFactory loggerFactory)
    {
        // El logger se inyecta por el contenedor de DI del isolated worker.
        // Es .NET normal y corriente: constructor injection, como en cualquier app.
        _logger = loggerFactory.CreateLogger<QueueDepthMonitor>();
    }

    // El atributo [Function] marca este método como una función ejecutable.
    // [TimerTrigger] dice CUÁNDO se ejecuta: la expresión NCRONTAB de 6 campos.
    // "*/10 * * * * *" = cada 10 segundos (segundo, minuto, hora, día, mes, díasemana).
    [Function("QueueDepthMonitor")]
    public async Task Run([TimerTrigger("*/10 * * * * *")] TimerInfo timer)
    {
        // Misma cadena y mismo arreglo de versión de API que en el worker del Día 2.
        // Azurite 3.35 no entiende la API más nueva del SDK -> fijamos 2025-11-05.
        string connectionString =
            Environment.GetEnvironmentVariable("AZURITE_CONNECTION")!;

        const string queueName = "facturas";

        var options = new QueueClientOptions(QueueClientOptions.ServiceVersion.V2025_11_05);
        var queueClient = new QueueClient(connectionString, queueName, options);
        await queueClient.CreateIfNotExistsAsync();

        // AQUÍ está el sensor. GetProperties devuelve metadatos de la cola,
        // entre ellos ApproximateMessagesCount: cuántos mensajes hay esperando.
        // "Approximate" no es un descuido: en un sistema distribuido el conteo
        // es eventualmente consistente, puede ir un pelín por detrás. Suficiente
        // para decidir escalado; nadie necesita el número exacto al milisegundo.
        var properties = await queueClient.GetPropertiesAsync();
        int depth = properties.Value.ApproximateMessagesCount;

        int.TryParse(Environment.GetEnvironmentVariable("MESSAGES_PER_REPLICA"), out int messagesPerReplica);
        if (messagesPerReplica == 0) messagesPerReplica = 10;
        
        int.TryParse(Environment.GetEnvironmentVariable("MAX_QUEUE_DEPTH"), out int maxQueueDepth);
        if (maxQueueDepth == 0) maxQueueDepth = 100;
        
        int.TryParse(Environment.GetEnvironmentVariable("MIN_REPLICAS"), out int minReplicas);
        if (minReplicas == 0) minReplicas = 1;
        
        int.TryParse(Environment.GetEnvironmentVariable("MAX_REPLICAS"), out int maxReplicas);
        if (maxReplicas == 0) maxReplicas = 10;
        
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
    }
}