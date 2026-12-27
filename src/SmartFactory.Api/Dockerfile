FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props .
COPY src/SmartFactory.Domain/SmartFactory.Domain.csproj src/SmartFactory.Domain/
COPY src/SmartFactory.Application/SmartFactory.Application.csproj src/SmartFactory.Application/
COPY src/SmartFactory.Infrastructure/SmartFactory.Infrastructure.csproj src/SmartFactory.Infrastructure/
COPY src/SmartFactory.Api/SmartFactory.Api.csproj src/SmartFactory.Api/

RUN dotnet restore src/SmartFactory.Api/SmartFactory.Api.csproj

COPY src/SmartFactory.Domain/ src/SmartFactory.Domain/
COPY src/SmartFactory.Application/ src/SmartFactory.Application/
COPY src/SmartFactory.Infrastructure/ src/SmartFactory.Infrastructure/
COPY src/SmartFactory.Api/ src/SmartFactory.Api/

RUN dotnet publish src/SmartFactory.Api/SmartFactory.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "SmartFactory.Api.dll"]
