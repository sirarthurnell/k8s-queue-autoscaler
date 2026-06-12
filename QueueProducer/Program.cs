using Azure.Storage.Queues;

// Misma cadena oficial de Azurite, solo el endpoint de cola.
string connectionString =
    "DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;QueueEndpoint=http://127.0.0.1:10001/devstoreaccount1;";

const string queueName = "facturas";

// Mismo arreglo de versión que en el worker: Azurite 3.35 no entiende la API más nueva.
var options = new QueueClientOptions(QueueClientOptions.ServiceVersion.V2025_11_05);
var queueClient = new QueueClient(connectionString, queueName, options);
await queueClient.CreateIfNotExistsAsync();

// Envío 5 mensajes de prueba, como si fueran trabajos de facturación.
var numMessages = 30;
for (int i = 1; i <= numMessages; i++)
{
    string body = $"Factura {Guid.NewGuid():N} (#{i:000})";
    await queueClient.SendMessageAsync(body);
    Console.WriteLine($"[producer] Enviado: {body}");
}

Console.WriteLine($"[producer] Hecho. {numMessages} mensajes en la cola.");