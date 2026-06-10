# --- Fase 1: build ---
# Imagen con el SDK de .NET 10 para compilar. Es pesada (trae compilador, etc.),
# por eso NO será la imagen final: solo la usamos para construir.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copio solo el .csproj primero y restauro paquetes. Truco de caché de Docker:
# si el .csproj no cambia, Docker reutiliza la capa de restore y no vuelve a
# bajar NuGet en cada build. Acelera muchísimo las reconstrucciones.
COPY QueueWorker.csproj .
RUN dotnet restore

# Ahora copio el resto del código y publico en modo Release.
COPY . .
RUN dotnet publish -c Release -o /app

# --- Fase 2: runtime ---
# Imagen final, MUCHO más ligera: solo el runtime de .NET 10, sin compilador.
# OJO: runtime:10.0, NO 9.0. Tu worker es net10.0; con la 9.0 petaría al arrancar.
FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .

# El comando que se ejecuta al arrancar el contenedor: lanzar el worker.
ENTRYPOINT ["dotnet", "QueueWorker.dll"]