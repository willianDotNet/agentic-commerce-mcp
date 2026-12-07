FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY agentic-commerce-mcp.slnx ./
COPY src/AgenticCommerce.Domain/AgenticCommerce.Domain.csproj src/AgenticCommerce.Domain/
COPY src/AgenticCommerce.Application/AgenticCommerce.Application.csproj src/AgenticCommerce.Application/
COPY src/AgenticCommerce.McpServer/AgenticCommerce.McpServer.csproj src/AgenticCommerce.McpServer/
COPY src/AgenticCommerce.Infrastructure/AgenticCommerce.Infrastructure.csproj src/AgenticCommerce.Infrastructure/
COPY src/AgenticCommerce.Api/AgenticCommerce.Api.csproj src/AgenticCommerce.Api/
COPY tests/AgenticCommerce.Tests/AgenticCommerce.Tests.csproj tests/AgenticCommerce.Tests/

RUN dotnet restore src/AgenticCommerce.Api/AgenticCommerce.Api.csproj

COPY src/ src/
COPY samples/ samples/

RUN dotnet publish src/AgenticCommerce.Api/AgenticCommerce.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
COPY samples/ samples/

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "AgenticCommerce.Api.dll"]
