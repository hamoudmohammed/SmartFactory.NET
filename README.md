# SmartFactory.NET

[![CI](https://img.shields.io/badge/CI-GitHub%20Actions-2088FF?logo=githubactions&logoColor=white)](.github/workflows/ci.yml)
[![.NET 10](https://img.shields.io/badge/.NET-10%20LTS-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![WPF MVVM](https://img.shields.io/badge/Desktop-WPF%20MVVM-0EA5E9)](src/SmartFactory.Desktop)
[![PostgreSQL](https://img.shields.io/badge/Database-PostgreSQL%2017-336791?logo=postgresql&logoColor=white)](docker-compose.yml)
[![MQTT](https://img.shields.io/badge/Protocol-MQTT%205.0-660066)](src/SmartFactory.Infrastructure/Mqtt)
[![License: MIT](https://img.shields.io/badge/License-MIT-10B981.svg)](LICENSE)

**SmartFactory.NET** is an industrial monitoring, machine control simulation, and Manufacturing Execution System (MES) portfolio project built with **C# and .NET 10 LTS**. It models a realistic multi-machine manufacturing floor with MQTT telemetry ingestion, safety-interlocked state machines, OEE production tracking, automated alarm handling, preventive maintenance scheduling, real-time SignalR streaming, and a native Windows WPF MVVM operator console.

> **Safety & Simulation Disclaimer**  
> SmartFactory.NET operates strictly in a **simulated industrial environment**. All machine states, telemetry signals, safety interlocks, emergency stops, and control commands affect virtual in-memory equipment only. This software is **not certified** (e.g., IEC 61508 / ISO 13849) for, and must never be connected to, real physical machinery or safety-critical control systems.

---

## Screenshots

*All screenshots below were captured directly from the running WPF desktop client connected live to the ASP.NET Core Web API and SignalR hub on Windows.*

### Real-Time Dashboard (Dark Theme — English)
![SmartFactory.NET Dashboard Dark](docs/screenshots/dashboard-dark.png)

### Machine Control Panel & Safety Interlocks
![SmartFactory.NET Machines Control](docs/screenshots/machines-dark.png)

### Production Orders & OEE Analytics
![SmartFactory.NET Production Orders](docs/screenshots/production-dark.png)
![SmartFactory.NET Analytics](docs/screenshots/analytics-dark.png)

### Light Theme & German Localization (`de-DE`)
![SmartFactory.NET Dashboard Light German](docs/screenshots/dashboard-light-de.png)

---

## Main Features

- **Multi-Machine Industrial Simulator (`SmartFactory.Simulator`)**
  - Simulates 6 distinct factory assets: **CNC Milling Center (`CNC-01`)**, **Fiber Laser Cutter (`LASER-01`)**, **Hydraulic Forming Press (`PRESS-01`)**, **Main Assembly Conveyor (`CONV-01`)**, **6-Axis Welding Robot (`ROBOT-01`)**, and **End-of-Line Packager (`PACK-01`)**.
  - Generates physics-inspired telemetry (temperature with thermal inertia, pressure, motor RPM, vibration, power draw, production count, and operating hours) using thread-safe `System.Threading.Lock` synchronization.
  - Enforces a deterministic 7-state finite state machine (`Idle`, `Starting`, `Running`, `Warning`, `Fault`, `Maintenance`, `EmergencyStop`) with safety guard door, LOTO maintenance lockout, critical threshold, and emergency-stop interlocks.
- **Industrial MQTT Communication Layer**
  - Uses **MQTTnet v5** over Eclipse Mosquitto for telemetry (`smartfactory/machines/{code}/telemetry`), status transitions (`.../status`), and control commands (`.../commands`).
  - Handles broker outages, automatic exponential-backoff reconnection, subscription restoration, and strict JSON/topic payload validation.
- **ASP.NET Core REST API & Real-Time SignalR Hub (`SmartFactory.Api`)**
  - Clean RESTful endpoints documented with **Swagger / OpenAPI** (root `/` redirects to `/swagger`), plus liveness (`/health/live`) and dependency-aware readiness (`/health`, `/health/ready`) probes (database connectivity + MQTT status) wired into Docker Compose healthchecks.
  - **JWT Bearer authentication** with Role-Based Access Control (`Operator` and `Administrator`), PBKDF2-SHA256 salted password hashing, login rate limiting (`429 Too Many Requests`), configurable CORS origins, defensive HTTP security headers, `X-Correlation-ID` request tracing (propagated into Serilog and RFC 7807 `ProblemDetails`), Gzip/Brotli response compression, and immutable security audit logging.
  - **Operational CSV Exports** for alarms, machine telemetry, and administrator audit logs with RFC 4180 escaping and spreadsheet formula-injection neutralization.
  - **SignalR (`/hubs/factory`)** broadcasts live telemetry, machine state changes, alarms, system events, and factory KPIs.
- **Production & OEE Management**
  - Manage production orders, machine assignments, target/completed/rejected counts, cycle times, and batch records.
  - Real-time **Overall Equipment Effectiveness (OEE)** calculation: `OEE = Availability × Performance × Quality`.
- **Alarm Center & Maintenance Management**
  - Automatic warning and critical alarm generation with deduplication, acknowledgment, resolution, auto-recovery, and administrator fault injection (`OVERHEAT`, `OVERPRESSURE`, `VIBRATION_SPIKE`, `POWER_SURGE`).
  - Operating-hours tracking, preventive/corrective maintenance scheduling, overdue detection, and **rule-based anomaly detection** (deterministic engineering rules for idle power draw, rapid thermal drift, vibration-to-RPM ratio, and pressure instability — transparently documented as non-ML).
- **Industrial WPF MVVM Desktop Application (`SmartFactory.Desktop`)**
  - Built with **WPF**, **CommunityToolkit.Mvvm**, and **LiveCharts2** (SkiaSharp).
  - Dynamic **Dark & Light themes** and runtime **English (`en-US`) / German (`de-DE`)** localization.
  - Full 7-section sidebar navigation: *Dashboard, Machines, Production, Alarms, Maintenance, Analytics, Settings*, including one-click CSV export for alarms, machine telemetry, and administrator audit logs.

---

## Technology Stack

| Layer | Technologies |
|---|---|
| Runtime & Language | C# 13 / .NET 10 LTS |
| Desktop UI | WPF (`net10.0-windows`), MVVM, CommunityToolkit.Mvvm, LiveCharts2 (SkiaSharp) |
| Backend API | ASP.NET Core Web API, SignalR, JWT Bearer Auth, Swashbuckle / OpenAPI |
| Industrial Messaging | MQTTnet v5, Eclipse Mosquitto 2 |
| Data Access | Entity Framework Core 10, PostgreSQL 17 (`Npgsql`), SQLite (local/test fallback) |
| Observability | Serilog structured logging, RFC 7807 `ProblemDetails` global error middleware |
| Quality & DevOps | xUnit, `WebApplicationFactory`, Docker Compose, GitHub Actions CI |

---

## Architecture

SmartFactory.NET follows pragmatic **Clean Architecture** with strict dependency inversion and zero unnecessary generic-repository boilerplate.

```mermaid
flowchart LR
    subgraph ShopFloor["Simulated Shop Floor"]
        SIM["SmartFactory.Simulator\n(6 Thread-Safe Machines)"]
    end

    subgraph Messaging["Industrial Messaging"]
        MQTT["Eclipse Mosquitto\nMQTT 5.0 Broker"]
    end

    subgraph Backend["Backend Services"]
        API["SmartFactory.Api\nASP.NET Core + SignalR Hub"]
        INFRA["SmartFactory.Infrastructure\nEF Core + MQTT Client + JWT"]
        APP["SmartFactory.Application\nDTOs, Contracts, Anomaly Rules"]
        DOM["SmartFactory.Domain\nEntities, State Machine, OEE"]
        DB[("PostgreSQL 17\nRelational Database")]
    end

    subgraph Clients["Operator Workstation"]
        WPF["SmartFactory.Desktop\nWPF MVVM + LiveCharts2"]
    end

    SIM -- "Publish Telemetry / Status" --> MQTT
    MQTT -- "Dispatch Commands" --> SIM
    MQTT <--> API
    API --> INFRA --> APP --> DOM
    INFRA <--> DB
    WPF <-- "REST API (JWT)" --> API
    WPF <-- "SignalR Live Stream" --> API
```

### Machine State Machine & Safety Interlocks

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Starting : Start (Interlocks OK)
    Starting --> Running : Warm-up Complete
    Running --> Warning : Warning Threshold Exceeded
    Warning --> Running : Telemetry Normalized
    Running --> Idle : Controlled Stop
    Warning --> Idle : Controlled Stop
    Running --> Fault : Critical Limit / Door Open
    Warning --> Fault : Critical Limit
    Starting --> Fault : Interlock Trip
    Fault --> Idle : Reset Fault (Alarms Ack + Safe)
    Idle --> Maintenance : Enter Maintenance (LOTO)
    Fault --> Maintenance : Enter Maintenance (LOTO)
    Maintenance --> Idle : Exit Maintenance (LOTO Clear)
    Idle --> EmergencyStop : E-Stop
    Starting --> EmergencyStop : E-Stop
    Running --> EmergencyStop : E-Stop
    Warning --> EmergencyStop : E-Stop
    Fault --> EmergencyStop : E-Stop
    Maintenance --> EmergencyStop : E-Stop
    EmergencyStop --> Idle : Release E-Stop + Door Closed
```

### Solution Structure

```text
SmartFactory.NET/
├── src/
│   ├── SmartFactory.Domain/          # Core entities, enums, state machine, interlocks, OEE & threshold rules
│   ├── SmartFactory.Application/     # Service interfaces, DTOs, MQTT contracts, rule-based anomaly detector
│   ├── SmartFactory.Infrastructure/  # EF Core DbContext, PostgreSQL migrations, seeder, MQTTnet v5, JWT/PBKDF2
│   ├── SmartFactory.Api/             # ASP.NET Core REST API, SignalR FactoryHub, MQTT bridge, Swagger, Serilog
│   ├── SmartFactory.Desktop/         # WPF MVVM client, Dark/Light themes, EN/DE i18n, LiveCharts2
│   └── SmartFactory.Simulator/       # Multi-machine industrial simulator worker
├── tests/
│   ├── SmartFactory.UnitTests/       # State machine, safety interlocks, OEE, telemetry, MQTT, concurrency tests
│   └── SmartFactory.IntegrationTests/# End-to-end REST API, RBAC, EF Core, alarm & production workflows
├── docker/mosquitto/                 # Mosquitto broker configuration
├── docs/                             # Implementation plan, progress log, and real UI screenshots
├── .github/workflows/ci.yml          # Linux + Windows GitHub Actions CI pipeline
├── docker-compose.yml                # PostgreSQL + Mosquitto + API + Simulator stack
├── SmartFactory.sln
├── .env.example
├── LICENSE
└── README.md
```

---

## Database Schema

PostgreSQL 17 relational schema managed via EF Core migrations (`src/SmartFactory.Infrastructure/Persistence/Migrations/`):

```mermaid
erDiagram
    Machines ||--o{ MachineTelemetry : records
    Machines ||--o{ MachineEvents : logs
    Machines ||--o{ Alarms : triggers
    Machines ||--o{ ProductionOrders : executes
    Machines ||--o{ MaintenanceRecords : schedules
    ProductionOrders ||--o{ ProductionRecords : contains
    Users ||--o{ AuditLogs : performs

    Machines {
        uuid Id PK
        string Code UK
        string Name
        string Type
        string Status
        double TotalOperatingHours
        long TotalProductionCount
    }
    MachineTelemetry {
        bigint Id PK
        uuid MachineId FK
        timestamptz Timestamp
        double TemperatureC
        double PressureBar
        double MotorSpeedRpm
        double VibrationMmS
        double PowerConsumptionKw
    }
    ProductionOrders {
        uuid Id PK
        string OrderNumber UK
        uuid MachineId FK
        int TargetQuantity
        int CompletedUnits
        int RejectedUnits
        string Status
    }
    Alarms {
        uuid Id PK
        uuid MachineId FK
        string Code
        string Severity
        string Status
        timestamptz TriggeredAt
    }
```

Tables included: `Machines`, `MachineTelemetry`, `MachineEvents`, `ProductionOrders`, `ProductionRecords`, `Alarms`, `MaintenanceRecords`, `Users`, and `AuditLogs` — with unique constraints (`Machine.Code`, `ProductionOrder.OrderNumber`, `User.Username`, `User.Email`) and composite time-series indexes (`(MachineId, Timestamp)`, `(MachineId, Status)`).

---

## Getting Started

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (with Windows Desktop Runtime to run `SmartFactory.Desktop`)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/) (for PostgreSQL + Mosquitto + containerized services)

### Option 1 — Full Distributed Stack with Docker Compose (Recommended)

1. Copy the environment template and set your own local secrets (never commit `.env`):
   ```bash
   cp .env.example .env
   ```
   Edit `.env` to set `POSTGRES_PASSWORD`, `SMARTFACTORY_JWT_SECRET` (minimum 32 characters), and optional demo passwords (`SMARTFACTORY_SEED_ADMIN_PASSWORD`, `SMARTFACTORY_SEED_OPERATOR_PASSWORD`).

2. Start PostgreSQL, Mosquitto MQTT broker, `SmartFactory.Api`, and `SmartFactory.Simulator`:
   ```bash
   docker compose up --build
   ```
   - REST API & Swagger UI: `http://localhost:5000/swagger`
   - Health endpoint: `http://localhost:5000/health`
   - SignalR hub: `http://localhost:5000/hubs/factory`
   - MQTT broker: `localhost:1883`

3. Launch the Windows WPF Desktop Client:
   ```powershell
   dotnet run --project src/SmartFactory.Desktop/SmartFactory.Desktop.csproj
   ```
   Sign in using the `admin` or `operator` account configured in your `.env`.

### Option 2 — Quick Local Development (Without Docker)

`appsettings.Development.json` supports a local SQLite database and an optional embedded telemetry fallback when no external MQTT broker is running:

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
$env:ASPNETCORE_URLS = "http://localhost:5000"
$env:Jwt__SecretKey = "ReplaceWithYourOwnLocalDevSecretKey_AtLeast32Chars!"
$env:SeedUsers__AdminPassword = "YourLocalAdminPassword!"
$env:SeedUsers__OperatorPassword = "YourLocalOperatorPassword!"

dotnet run --project src/SmartFactory.Api/SmartFactory.Api.csproj
```

In a second terminal on Windows:
```powershell
dotnet run --project src/SmartFactory.Desktop/SmartFactory.Desktop.csproj
```

---

## API, SignalR & MQTT Reference

### REST API Highlights (Swagger available at `/swagger`)

| Area | Endpoints | Access |
|---|---|---|
| Health | `GET /health`, `GET /health/ready` (database connectivity & MQTT status), `GET /health/live` (liveness), `GET /` (redirects to `/swagger`) | Public |
| Auth | `POST /api/auth/login` (rate-limited), `GET /api/auth/me`, `GET /api/auth/users`, `POST /api/auth/register` | Public / Auth / Admin |
| Dashboard | `GET /api/dashboard/overview`, `GET /api/dashboard/analytics`, `GET /api/dashboard/audit-logs`, `GET /api/dashboard/audit-logs/export` | Auth / Admin |
| Machines | `GET /api/machines`, `GET /api/machines/{id}`, `GET /api/machines/{id}/telemetry`, `GET /api/machines/{id}/telemetry/export`, `GET /api/machines/{id}/events`, `POST /api/machines/{id}/commands`, `PUT /api/machines/{id}/parameters`, `PUT /api/machines/{id}/thresholds` | Operator / Admin |
| Production | `GET/POST /api/production-orders`, `PATCH /api/production-orders/{id}/status`, `POST /api/production-orders/{id}/records` | Operator / Admin |
| Alarms | `GET /api/alarms`, `GET /api/alarms/export`, `POST /api/alarms/{id}/acknowledge`, `POST /api/alarms/{id}/resolve`, `POST /api/alarms/simulate-fault/{machineId}` | Operator / Admin |
| Maintenance | `GET/POST /api/maintenance`, `POST /api/maintenance/{id}/complete`, `GET /api/maintenance/anomalies` | Operator / Admin |

### SignalR Real-Time Events (`/hubs/factory`)
- `TelemetryUpdated` — individual machine live telemetry sample
- `MachineUpdated` — updated machine summary card and state
- `AlarmTriggered` — newly generated, acknowledged, or resolved alarm
- `MachineEventLogged` — state transitions, command rejections, and fault logs
- `DashboardUpdated` — periodic factory-wide KPI snapshot

### MQTT Topic Convention
- `smartfactory/machines/{machineCode}/telemetry` (Simulator → API)
- `smartfactory/machines/{machineCode}/status` (Simulator → API)
- `smartfactory/machines/{machineCode}/commands` (API → Simulator)

---

## Automated Testing

Run the full unit and integration test suite:

```bash
dotnet test tests/SmartFactory.UnitTests/SmartFactory.UnitTests.csproj
dotnet test tests/SmartFactory.IntegrationTests/SmartFactory.IntegrationTests.csproj
```

**Verified Test Coverage (71 automated tests passing):**
- **Unit Tests (`SmartFactory.UnitTests` — 55 tests):**
  - Machine state machine valid & disallowed transitions
  - Safety interlocks (guard door, LOTO lockout, E-Stop release, critical limits, unacknowledged alarms)
  - OEE calculation & clamping edge cases
  - Threshold evaluator & telemetry plausibility validation
  - Deterministic rule-based anomaly detection
  - CSV serializer RFC 4180 escaping & spreadsheet formula-injection neutralization (alarms, telemetry, audit logs)
  - MQTT topic parsing & JSON schema validation
  - Multi-machine simulator lifecycle & concurrent thread-safety stress test
  - EF Core database seeding idempotency, PBKDF2 password hashing, and JWT key enforcement
- **Integration Tests (`SmartFactory.IntegrationTests` — 16 end-to-end suites):**
  - Liveness (`/health/live`) and dependency-aware readiness (`/health`, `/health/ready`) probes, root `/` → `/swagger` redirect, and security headers
  - JWT authentication (`401 Unauthorized`), Operator vs. Administrator RBAC (`403 Forbidden` vs `200 OK`), login rate limiting (`429 Too Many Requests`), and configurable CORS enforcement
  - `X-Correlation-ID` generation, validation, and propagation into RFC 7807 `ProblemDetails` (`application/problem+json` + `traceId` + `correlationId`)
  - Gzip/Brotli response compression for JSON API and CSV export responses
  - Machine command execution, E-Stop state transitions, and interlock rejection (`422 Unprocessable Entity`)
  - Production order creation, batch recording, and OEE computation
  - Fault simulation, alarm acknowledgment/resolution, and maintenance completion
  - Telemetry ingestion auto-alarm generation and auto-recovery
  - Operational CSV export endpoints for alarms, machine telemetry, and admin-only audit logs

---

## Key Design Decisions

1. **Pragmatic Clean Architecture:** Core business rules (state machine, interlocks, OEE, thresholds) live in a dependency-free `Domain` project, while `Infrastructure` encapsulates EF Core and MQTTnet v5 without redundant generic repository wrappers.
2. **Custom MQTTnet v5 Resilience Wrapper:** MQTTnet v5 removed the legacy `ManagedClient`. `MqttCommunicationService` implements thread-safe connection lifecycle management, exponential-backoff reconnects, and automatic subscription restoration.
3. **Explicit Rule-Based Anomaly Detection:** Anomaly alerts use transparent deterministic engineering rules (thermal rise rate, vibration-to-RPM ratio, idle power draw, hydraulic pressure spread) rather than falsely claiming machine learning. Predictive ML maintenance is scoped as a future extension.
4. **Zero Hardcoded Secrets:** Database passwords, JWT signing keys, and demo account credentials are injected exclusively via environment variables or user secrets.

---

## Development Roadmap & Known Limitations

### Completed Roadmap
- [x] Phase 1: Clean Architecture solution, domain models, state machine, EF Core PostgreSQL schema & migration
- [x] Phase 2: Thread-safe 6-machine simulator and MQTTnet v5 industrial messaging
- [x] Phase 3: ASP.NET Core REST API, JWT RBAC, SignalR hub, MQTT bridge, Swagger/OpenAPI
- [x] Phase 4: WPF MVVM desktop application with Dark/Light themes, EN/DE localization, and real-time dashboard
- [x] Phase 5: Interactive machine control, production orders/OEE, alarm center, maintenance, analytics, and audit logs
- [x] Phase 6: Unit & integration tests, Docker Compose, GitHub Actions CI, and documentation

### Known Limitations & Future Extensions
- **Simulation Only:** Telemetry physics are simplified deterministic + noise models for software demonstration; no OPC UA / PLC hardware driver is attached.
- **WPF Platform Scope:** `SmartFactory.Desktop` targets `net10.0-windows` (Windows only); all backend services and the simulator are cross-platform Linux/Windows containers.
- **Mosquitto Dev Auth:** The included `docker/mosquitto/mosquitto.conf` allows anonymous local container networking for developer convenience; production deployments should enable TLS and broker credentials (`Mqtt__Username`, `Mqtt__Password`, `Mqtt__UseTls=true`).
- **Optional Future Extensions:** OPC UA adapter, time-series retention/downsampling policies (TimescaleDB), and ML-based predictive maintenance trained on historical telemetry.

---

## Author & License

**Author:** Mohammed Odai Hamoud  
Licensed under the [MIT License](LICENSE).
