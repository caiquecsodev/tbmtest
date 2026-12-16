# Imagem única para a API e o worker. O projeto vem do argumento PROJECT:
#   docker build --build-arg PROJECT=Orders.Api .
#   docker build --build-arg PROJECT=Orders.Worker .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG PROJECT
WORKDIR /src

# Restaura primeiro só com os .csproj, para o cache do Docker reaproveitar os pacotes.
COPY Directory.Build.props Directory.Packages.props ./
COPY src/Orders.Domain/Orders.Domain.csproj src/Orders.Domain/
COPY src/Orders.Infrastructure/Orders.Infrastructure.csproj src/Orders.Infrastructure/
COPY src/Orders.Api/Orders.Api.csproj src/Orders.Api/
COPY src/Orders.Worker/Orders.Worker.csproj src/Orders.Worker/
RUN dotnet restore "src/${PROJECT}/${PROJECT}.csproj"

COPY src/ src/
RUN dotnet publish "src/${PROJECT}/${PROJECT}.csproj" -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
ARG PROJECT

# curl é usado pelo healthcheck do Docker Compose.
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app .

ENV ASPNETCORE_HTTP_PORTS=8080 \
    APP_DLL=${PROJECT}.dll
EXPOSE 8080

# Usuário sem privilégios definido pela imagem oficial do .NET.
USER $APP_UID

ENTRYPOINT ["sh", "-c", "exec dotnet \"$APP_DLL\""]
