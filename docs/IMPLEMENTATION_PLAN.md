# SmartFactory.NET — Implementation Plan

**Author:** Mohammed Odai Hamoud  
**Target Framework:** .NET 10 LTS  
**Architecture:** Clean Architecture + Modular Industrial Telemetry Pipeline

> **Safety Disclaimer:** SmartFactory.NET simulates industrial factory equipment strictly in software. It is not certified for, and must never be connected to, real physical machinery or safety-critical control systems.

## 1. Solution Architecture

```text
SmartFactory.NET/
├── src/
│   ├── SmartFactory.Domain/          # Core entities, enums, state machine, safety interlocks, OEE calculator, domain rules
│   ├── SmartFactory.Application/     # Use cases, DTOs, service interfaces, validators, MQTT contracts, rule-based anomaly detection
│   ├── SmartFactory.Infrastructure/  # EF Core + PostgreSQL, repositories, migrations, seed data, JWT auth, MQTT client service
│   ├── SmartFactory.Api/             # ASP.NET Core Web API, SignalR hub, MQTT bridge hosted service, Swagger/OpenAPI, Serilog
│   ├── SmartFactory.Desktop/         # WPF MVVM desktop client (CommunityToolkit.Mvvm, LiveCharts2, Dark/Light themes, EN/DE i18n)
│   └── SmartFactory.Simulator/       # Multi-machine industrial simulator worker publishing telemetry & receiving commands over MQTT
├── tests/
│   ├── SmartFactory.UnitTests/       # xUnit unit tests (state machine, interlocks, OEE, alarms, telemetry validation, anomaly rules)
│   └── SmartFactory.IntegrationTests/# xUnit integration tests (WebApplicationFactory, REST API, EF Core, MQTT message pipeline)
├── docs/
├── .github/workflows/
├── docker-compose.yml
├── SmartFactory.sln
├── README.md
├── LICENSE
└── .gitignore
```

## 2. Development Phases

### Phase 1 — Architecture, Solution Structure, Domain Models & Database
- Initialize Git repository, `.NET 10` solution, and 8 projects.
- Implement domain entities (`Machine`, `MachineTelemetry`, `MachineEvent`, `ProductionOrder`, `ProductionRecord`, `Alarm`, `MaintenanceRecord`, `User`, `AuditLog`).
- Implement machine state machine (`Idle`, `Starting`, `Running`, `Warning`, `Fault`, `Maintenance`, `EmergencyStop`), safety interlocks, and OEE domain calculator.
- Configure EF Core with PostgreSQL (`Npgsql`), entity configurations, indexes, relationships, initial migration, and realistic factory seed data (6 machines, initial orders, maintenance schedules, default operator/admin demo accounts configured via options/env).
- Build and verify unit tests for Phase 1.

### Phase 2 — Machine Simulator, State Machine & Industrial MQTT Communication
- Implement 6 distinct simulated machines (`CNC Milling Machine`, `Laser Cutting Machine`, `Hydraulic Press`, `Conveyor Belt`, `Robotic Arm`, `Packaging Machine`) with realistic physics-inspired telemetry profiles, thermal ramp-up, vibration coupling, power draw, cycle output, and thread-safe state updates.
- Implement MQTTnet v5 industrial messaging layer with topic conventions (`smartfactory/machines/{code}/telemetry`, `.../status`, `.../commands`), JSON schema validation, connection failure handling, and exponential-backoff automatic reconnection.
- Add fault injection & configurable threshold control rules.
- Verify simulator and MQTT message handling with automated unit tests.

### Phase 3 — REST API & Real-Time SignalR Communication
- Build ASP.NET Core Web API with controllers for Auth, Machines, Telemetry, Production Orders, Alarms, Maintenance, Analytics/Dashboard, and Audit Logs.
- Implement JWT Bearer authentication with role-based access (`Operator`, `Administrator`), secure password hashing (`PBKDF2`), and environment-driven secret configuration (no hardcoded production secrets).
- Implement SignalR `FactoryHub` broadcasting live telemetry, machine status changes, alarms, and dashboard KPIs.
- Implement MQTT-to-Backend bridge background service (ingests MQTT telemetry, evaluates alarm rules and rule-based anomaly detection, persists to DB, broadcasts via SignalR, and dispatches machine commands back over MQTT).
- Configure Serilog structured logging, global exception middleware (`ProblemDetails`), Fluent/DataAnnotations validation, Swagger/OpenAPI with JWT auth, and graceful shutdown.

### Phase 4 — WPF Desktop Application & Real-Time Dashboard
- Build a polished industrial WPF MVVM desktop client using `CommunityToolkit.Mvvm` and `LiveCharts2`.
- Implement original Dark and Light industrial themes with dynamic resource dictionary switching.
- Implement English (`en-US`) and German (`de-DE`) localization with live language switching.
- Build modern sidebar navigation (`Dashboard`, `Machines`, `Production`, `Alarms`, `Maintenance`, `Analytics`, `Settings`) with connection status badge, active user role badge, and responsive layout.
- Connect to REST API and SignalR `FactoryHub` for live KPI cards, real-time LiveCharts2 telemetry graphs, and live system events feed.

### Phase 5 — Production, Alarms, Maintenance & Analytics Views & Services
- Complete full interactive desktop views and backend workflows:
  - **Machines:** overview cards, detail control panel (Start, Stop, Emergency Stop, Reset Fault, Maintenance mode, parameter adjustments, threshold editing, historical telemetry chart).
  - **Production:** create/assign/start/complete production orders, track target vs completed/rejected units, cycle time, live progress bars, and real-time OEE breakdown (Availability × Performance × Quality).
  - **Alarms:** active/history alarm center, warning/critical badges, acknowledge/resolve actions, threshold management, and simulated fault trigger for demonstrations.
  - **Maintenance:** operating-hours tracking, due/overdue maintenance reminders, service log creation, and rule-based anomaly detection alerts (explicitly documented as deterministic rules, not ML).
  - **Analytics:** OEE comparison charts, energy consumption breakdown, machine uptime/production trends.
  - **Settings:** API/SignalR endpoint config, theme toggle, EN/DE language selector, user session & role management.

### Phase 6 — Automated Testing, Docker, CI/CD & Documentation
- Expand xUnit unit and integration test suites covering all required domains and API endpoints.
- Add Dockerfiles for API and Simulator, Mosquitto MQTT broker configuration, and `docker-compose.yml` (PostgreSQL + Mosquitto + API + Simulator).
- Add GitHub Actions CI workflow (`.github/workflows/ci.yml`) for build, test, and format/quality verification.
- Capture real screenshots of the running WPF desktop application (if executable in this Windows session) and finalize comprehensive English `README.md` with Mermaid architecture diagrams, database schema, setup guide, API reference, design decisions, and limitations.
