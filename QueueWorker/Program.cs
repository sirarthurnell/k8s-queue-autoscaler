using Azure.Storage.Queues;
using Azure.Storage.Queues.Models;

// Prefer env var, fallback to local Azurite endpoint for dev.
string connectionString = Environment.GetEnvironmentVariable("AZURITE_CONNECTION")
    ?? "DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;QueueEndpoint=http://127.0.0.1:10001/devstoreaccount1;";

const string queueName = "facturas"; // Billing work queue.

// Pin a service version supported by the local Azurite build.
var options = new QueueClientOptions(QueueClientOptions.ServiceVersion.V2025_11_05);
var queueClient = new QueueClient(connectionString, queueName, options);

// Idempotent startup: ensure queue exists.
await queueClient.CreateIfNotExistsAsync();

Console.WriteLine($"[worker] Escuchando la cola '{queueName}'. Ctrl+C para salir.");

// Consume in batches: receive, process, then delete.
while (true)
{
    // Hide claimed messages temporarily to avoid duplicate processing.
    QueueMessage[] messages = (await queueClient.ReceiveMessagesAsync(
        maxMessages: 10,
        visibilityTimeout: TimeSpan.FromSeconds(30))).Value;

    if (messages.Length == 0)
    {
        // Back off when queue is empty.
        await Task.Delay(TimeSpan.FromSeconds(2));
        continue;
    }

    foreach (QueueMessage message in messages)
    {
        // Placeholder for business processing.
        Console.WriteLine($"[worker] Procesando: {message.MessageText}");

        // Acknowledge only after successful processing.
        await queueClient.DeleteMessageAsync(message.MessageId, message.PopReceipt);
    }
}