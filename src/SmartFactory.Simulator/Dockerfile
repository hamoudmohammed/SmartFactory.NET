FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props .
COPY src/SmartFactory.Domain/SmartFactory.Domain.csproj src/SmartFactory.Domain/
COPY src/SmartFactory.Application/SmartFactory.Application.csproj src/SmartFactory.Application/
COPY src/SmartFactory.Infrastructure/SmartFactory.Infrastructure.csproj src/SmartFactory.Infrastructure/
COPY src/SmartFactory.Simulator/SmartFactory.Simulator.csproj src/SmartFactory.Simulator/

RUN dotnet restore src/SmartFactory.Simulator/SmartFactory.Simulator.csproj

COPY src/SmartFactory.Domain/ src/SmartFactory.Domain/
COPY src/SmartFactory.Application/ src/SmartFactory.Application/
COPY src/SmartFactory.Infrastructure/ src/SmartFactory.Infrastructure/
COPY src/SmartFactory.Simulator/ src/SmartFactory.Simulator/

RUN dotnet publish src/SmartFactory.Simulator/SmartFactory.Simulator.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
USER $APP_UID

ENTRYPOINT ["dotnet", "SmartFactory.Simulator.dll"]
