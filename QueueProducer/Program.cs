using Azure.Storage.Queues;

// Local Azurite connection string for queue endpoint.
string connectionString =
    "DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;QueueEndpoint=http://127.0.0.1:10001/devstoreaccount1;";

const string queueName = "facturas";

// Pin service version to match local Azurite support.
var options = new QueueClientOptions(QueueClientOptions.ServiceVersion.V2025_11_05);
var queueClient = new QueueClient(connectionString, queueName, options);
await queueClient.CreateIfNotExistsAsync();

// Seed test workload.
var numMessages = 30;
for (int i = 1; i <= numMessages; i++)
{
    string body = $"Factura {Guid.NewGuid():N} (#{i:000})";
    await queueClient.SendMessageAsync(body);
    Console.WriteLine($"[producer] Enviado: {body}");
}

Console.WriteLine($"[producer] Hecho. {numMessages} mensajes en la cola.");