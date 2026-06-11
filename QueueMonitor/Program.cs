using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Hosting;

var builder = FunctionsApplication.CreateBuilder(args);
builder.ConfigureFunctionsWebApplication();

// Nota: el template original traía OpenTelemetry + Azure Monitor exporter,
// que exige APPLICATIONINSIGHTS_CONNECTION_STRING y revienta el arranque en local.
// Lo quitamos: para desarrollo local no necesitamos telemetría a la nube.
// En producción se volvería a añadir, ya con la cadena de Application Insights inyectada.

builder.Build().Run();