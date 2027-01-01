# SmartFactory.NET — Development Progress

**Author:** Mohammed Odai Hamoud  
**Started:** 2026-12-23  

## Environment Inspection
- **OS:** Windows (x64)
- **Git:** 2.56.1.windows.2
- **Docker:** 29.10.2
- **.NET SDK:** Microsoft .NET SDK 10.0.405 (`Microsoft.AspNetCore.App`, `Microsoft.NETCore.App`, `Microsoft.WindowsDesktop.App` 10.0.16 — native WPF execution supported)

## Phase Checklist

| Phase | Scope | Status | Notes |
|---|---|---|---|
| Phase 1 | Architecture, solution structure, domain models, database | Done | 8 projects, 0 warnings/0 errors, PostgreSQL `InitialCreate` migration, 34 unit tests |
| Phase 2 | Machine simulator, state machine, MQTT communication | Done | 6 industrial machines, thread-safe simulation engine, MQTTnet v5 client with reconnect, 47 unit tests |
| Phase 3 | REST API, JWT RBAC, SignalR hub, MQTT bridge | Done | Full REST API, JWT RBAC, Swagger/OpenAPI, SignalR hub, MQTT bridge, 53 tests |
| Phase 4 | WPF MVVM desktop application & real-time dashboard | Done | Dark/Light themes, EN/DE localization, CommunityToolkit.Mvvm, LiveCharts2, live SignalR updates |
| Phase 5 | Production, alarms, maintenance, analytics | Done | Full interactive Machines, Production, Alarms, Maintenance, Analytics, and Settings/Audit views |
| Phase 6 | Automated testing, Docker, CI/CD, documentation | Done | 71/71 tests passing (55 unit + 16 integration), Docker Compose with API healthcheck, hardened GitHub Actions CI, 5 verified live WPF screenshots, full README |

## Architectural Decisions Log
1. **Clean Architecture (4 Core Layers + 2 Hosts):** Kept layers pragmatic without generic-repository boilerplate. `Domain` has zero external dependencies; `Application` defines focused interfaces, DTOs, MQTT contracts, and deterministic anomaly rules; `Infrastructure` owns EF Core (`Npgsql` + SQLite test support), MQTTnet v5 client, and security helpers.
2. **MQTTnet v5 Resilience Wrapper:** MQTTnet v5 removed the legacy `ManagedClient`. A dedicated, thread-safe `MqttCommunicationService` handles connection lifecycle, automatic exponential-backoff reconnection, subscription restoration, and payload validation.
3. **Rule-Based Anomaly Detection:** Implemented transparently as deterministic engineering rules (parasitic idle power draw, abnormal vibration-to-RPM ratio, rapid thermal drift, pressure instability) rather than claiming machine learning.
4. **No Hardcoded Secrets:** JWT signing keys, database credentials, and seeded demo credentials are resolved exclusively from configuration/environment variables.
5. **Dynamic WPF Theming & Localization:** Implemented via swappable `ResourceDictionary` files (`DarkTheme.xaml` / `LightTheme.xaml`, `Strings.en.xaml` / `Strings.de.xaml`) with live runtime toggling.
6. **Live Visual Verification:** Ran `SmartFactory.Api` + `SmartFactory.Desktop` end-to-end on Windows, inspected captured PNGs, fixed Skia chart canvas backgrounds, header `DockPanel` pill sizing, axis label steps, and dark-mode ComboBox contrast.
7. **Operational Hardening, Observability & Exports:** Added liveness (`/health/live`) and dependency-aware readiness (`/health`, `/health/ready`) probes (wired into `docker-compose.yml` healthchecks), login rate limiting, configurable CORS, defensive HTTP security headers, `X-Correlation-ID` tracing (Serilog + RFC 7807 `application/problem+json`), Gzip/Brotli response compression, hardened GitHub Actions CI (`concurrency`, Compose validation, coverage upload), and CSV exports (API + WPF desktop) for alarms, telemetry, and admin audit logs with formula-injection neutralization.

## Known Issues & Limitations
- Local `docker/mosquitto/mosquitto.conf` enables `allow_anonymous true` strictly for local Docker Compose demonstration; production deployments should configure MQTT TLS and authentication.
- `SmartFactory.Desktop` targets Windows (`net10.0-windows`); all other projects build and run cross-platform on Linux and Windows.
