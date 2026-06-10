using Azure.Storage.Queues;
using Azure.Storage.Queues.Models;

// --- Configuración ---
// Cadena de conexión de desarrollo de Azurite. NO es un secreto: es pública y fija,
// la misma para todo el mundo. La clave "Eby8..." es la credencial conocida del emulador.
// El truco está en QueueEndpoint: apunta a 127.0.0.1:10001, es decir, al PORT-FORWARD
// que tienes abierto en la otra terminal. Cuando dockericemos, esto cambiará a "azurite".
// Por eso lo leemos de una variable de entorno con un valor por defecto: la MISMA app,
// distinta dirección según dónde corra. Nunca se hardcodea la dirección.
string connectionString = Environment.GetEnvironmentVariable("AZURITE_CONNECTION")
    ?? "DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;QueueEndpoint=http://127.0.0.1:10001/devstoreaccount1;";

const string queueName = "facturas"; // el "tema" de nuestra cola: trabajos de facturación

// Cliente de la cola. Apunta a una cola concreta dentro de la cuenta.
// Fijamos la versión de API del Storage a una que Azurite 3.35 entienda.
// El SDK por defecto usaría una más nueva (2026-06-06) que el emulador aún no soporta.
// En producción contra Azure real no haría falta, pero fijar versión es una
// práctica legítima de compatibilidad, no un parche.
var options = new QueueClientOptions(QueueClientOptions.ServiceVersion.V2025_11_05);
var queueClient = new QueueClient(connectionString, queueName, options);

// Crea la cola si no existe. Idempotente: si ya está, no hace nada.
// En un consumidor real esto evita que el worker pete si arranca antes que el productor.
await queueClient.CreateIfNotExistsAsync();

Console.WriteLine($"[worker] Escuchando la cola '{queueName}'. Ctrl+C para salir.");

// --- Bucle de consumo: recibir -> procesar -> borrar ---
while (true)
{
    // Recibe hasta 10 mensajes de golpe (menos viajes de red = más eficiente).
    // visibilityTimeout: mientras los proceso, quedan OCULTOS para otros workers
    // durante 30s. Si me caigo antes de borrarlos, reaparecen y otro los reintenta.
    // Eso es la resiliencia de la que hablábamos: nadie pierde un mensaje por un fallo.
    QueueMessage[] messages = (await queueClient.ReceiveMessagesAsync(
        maxMessages: 10,
        visibilityTimeout: TimeSpan.FromSeconds(30))).Value;

    if (messages.Length == 0)
    {
        // Cola vacía: duermo un poco para no quemar CPU haciendo polling a lo loco.
        await Task.Delay(TimeSpan.FromSeconds(2));
        continue;
    }

    foreach (QueueMessage message in messages)
    {
        // 1. PROCESAR. Hoy es de mentira: solo imprimo. En el Proyecto 2,
        //    aquí entrará la llamada al LLM de Ollama. El hueco queda preparado.
        Console.WriteLine($"[worker] Procesando: {message.MessageText}");

        // 2. BORRAR, y solo DESPUÉS de procesar con éxito. Necesito MessageId +
        //    PopReceipt: el "recibo" que demuestra que fui yo quien lo cogió.
        //    Si borrara ANTES de procesar y luego fallara, perdería el mensaje.
        await queueClient.DeleteMessageAsync(message.MessageId, message.PopReceipt);
    }
}