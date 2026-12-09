# ✈️ AEROCACHE Airlines (EQ10 — `NODE_VUE_EQ10`) | Microservicio GDS de Vuelos v2.0

Sistema empresarial de microservicios para búsqueda de vuelos, mapa de asientos en tiempo real, bloqueo temporal de tarifas y asientos (*Hold*), emisión de reservas (*Bookings*) y boletos electrónicos IATA (`045-XXXXXXXXX`), operaciones postventa (check-in digital, pases de abordar QR, cambio de asiento/fecha, equipaje extra y cancelaciones), bus de eventos (**RabbitMQ Service Bus + Transactional Outbox CloudEvents v1.0**) y coexistencia multi-protocolo (**REST OpenAPI v2 + SOAP 1.1/1.2 WSDL**).

🌐 **Producción en vivo (Render Cloud):** [`https://apivuelosv1diegocevallos.onrender.com`](https://apivuelosv1diegocevallos.onrender.com)  
📘 **Swagger / OpenAPI UI:** [`https://apivuelosv1diegocevallos.onrender.com/swagger`](https://apivuelosv1diegocevallos.onrender.com/swagger)  
🩺 **Health & Telemetría:** [`https://apivuelosv1diegocevallos.onrender.com/api/v2/vuelos/health`](https://apivuelosv1diegocevallos.onrender.com/api/v2/vuelos/health)

---

## 🗺️ Diagrama General de Arquitectura e Integración (Booking B2B + Service Bus)

```mermaid
flowchart LR
    subgraph Integrador["Booking Prototipo Central (Orquestador)"]
        B_UI["Checkout & Selección de Asientos"]
        B_Core["Backend Booking (Saga Orchestrator)"]
        B_Poller["Consumidor de Eventos (/vuelos/eventos & Webhooks)"]
    end

    subgraph API_Layer["Aerocache.API (.NET 9 - Edge & Transporte)"]
        MW["ProblemDetailsExceptionMiddleware (RFC 7807)"]
        OAuth["OAuth2Controller (/oauth2/token)"]
        REST["Controllers REST v2 (/vuelos/* y /api/v2/vuelos/*)"]
        SOAP["PostSaleSoapService (/services/postsale.asmx)"]
        Worker["WebhookDispatcherWorker (BackgroundService)"]
    end

    subgraph Business_Layer["Aerocache.Business (Dominio & Service Bus)"]
        SearchSvc["FlightSearchService (IMemoryCache + SeatMap)"]
        HoldSvc["HoldService (Idempotency-Key & Bloqueo A320)"]
        BookSvc["BookingService (PNR + Emisión Boleto 045)"]
        PostSvc["PostSaleService (Check-in, Cancelación, Maletas)"]
        EventBus["RabbitMqEventBus (IEventBus)"]
    end

    subgraph Infra["Persistencia Multi-Esquema & Message Broker"]
        PG[("Supabase PostgreSQL\nschemas: flights | offers | bookings | events")]
        RMQ[["RabbitMQ Service Bus\nTopic Exchange: aerocache.events\nQueue: aerocache.webhooks.queue"]]
    end

    B_UI --> B_Core
    B_Core -->|"1. OAuth2 client_credentials"| OAuth
    B_Core -->|"2. Search / SeatMap / Hold / Book"| MW --> REST
    REST --> SearchSvc & HoldSvc & BookSvc & PostSvc
    SOAP --> PostSvc
    SearchSvc & HoldSvc & BookSvc & PostSvc -->|"UnitOfWork (EF Core)"| PG
    BookSvc & PostSvc -->|"3. PublishAsync(routingKey, payload)"| EventBus
    EventBus -->|"4a. AMQP Persistent Publish"| RMQ
    EventBus -->|"4b. Outbox CloudEvents v1.0"| PG
    RMQ -->|"5a. AsyncEventingBasicConsumer"| Worker
    Worker -->|"6a. Push HTTP POST Webhook"| B_Poller
    B_Poller -->|"5b. Pull GET /api/v2/vuelos/eventos?after="| REST
```

---

## 🚌 ¿Dónde está el Service Bus y cómo funciona? (Ubicación Exacta en el Código)

El proyecto implementa una **Arquitectura Orientada a Eventos (EDA)** híbrida que combina un **Message Broker AMQP (RabbitMQ)** para notificaciones *Push* por Webhooks y un **Transactional Outbox en PostgreSQL (`events."EventosPublicados"`)** bajo el estándar **CloudEvents v1.0** para consumo *Pull* incremental con cursor (`?after=`).

### 📍 Mapa de Archivos del Service Bus y Eventos

| Componente del Service Bus | Ruta Exacta en el Proyecto | Responsabilidad Técnica |
| :--- | :--- | :--- |
| **1. Contrato del Bus (`IEventBus`)** | `Aerocache.Business/Interfaces/IEventBus.cs` | Define la interfaz `PublishAsync<T>(string routingKey, T eventData)` y el sobre `IntegrationEvent<T>`. |
| **2. Productor RabbitMQ + Outbox (`RabbitMqEventBus`)** | `Aerocache.Business/Services/RabbitMqEventBus.cs` | Declara el *Topic Exchange* durable `aerocache.events`, publica mensajes persistentes (`DeliveryModes.Persistent`) por AMQP y guarda cada evento en `events."EventosPublicados"` en formato **CloudEvents v1.0** (`specversion: "1.0"`). |
| **3. Consumidor / Worker de Colas (`WebhookDispatcherWorker`)** | `Aerocache.API/Workers/WebhookDispatcherWorker.cs` | `BackgroundService` (`MS.G.Webhooks`) que declara la cola durable `aerocache.webhooks.queue`, enlaza los patrones `booking.*`, `flight.*` y `postsale.*`, consume con `AsyncEventingBasicConsumer` (`BasicAck` / `BasicNack`) y despacha peticiones HTTP `POST` con cabeceras `X-Aerocache-Event` y `X-Aerocache-Delivery`. |
| **4. Registro en Inyección de Dependencias** | `Aerocache.Business/DependencyInjection.cs` y `Aerocache.API/Program.cs` | Registra `AddSingleton<IEventBus, RabbitMqEventBus>()` en la capa de negocio y `AddHostedService<WebhookDispatcherWorker>()` en el arranque de la API. |
| **5. Endpoint de Eventos CloudEvents (`/eventos`)** | `Aerocache.API/Controllers/VuelosController.cs` y `Aerocache.Business/Services/VuelosService.cs` | Expone `GET /api/v2/vuelos/eventos?after={eventId}&limit={n}`, devolviendo los eventos en orden cronológico estricto sin saltos ni duplicados. |
| **6. Controlador de Suscripciones Webhook** | `Aerocache.API/Controllers/WebhooksController.cs` | Gestiona el alta, listado y baja de URLs suscriptoras (`GET/POST/DELETE /api/v2/vuelos/webhooks`). |
| **7. Entidades de Base de Datos de Eventos** | `Aerocache.DataAccess/Entities/Entities.cs` | Define `EventoPublicado` (esquema `events`), `EventoOutbox` (esquema `bookings`) y `SuscripcionWebhook`. |

### 🔄 Diagrama de Secuencia del Service Bus (Publicación Dual: AMQP + Outbox)

```mermaid
sequenceDiagram
    autonumber
    participant Svc as BookingService / PostSaleService
    participant Bus as RabbitMqEventBus (Aerocache.Business)
    participant RMQ as RabbitMQ Exchange (aerocache.events)
    participant DB as Supabase PostgreSQL (events.EventosPublicados)
    participant Wk as WebhookDispatcherWorker (Aerocache.API)
    participant Ext as Booking Central (Suscriptor / Poller)

    Svc->>Bus: PublishAsync("booking.confirmed", payload)
    activate Bus
    Bus->>RMQ: BasicPublishAsync(exchange: "aerocache.events", routingKey: "booking.confirmed")
    Bus->>DB: INSERT INTO events."EventosPublicados" (Id: "evt-vue-...", SpecVersion: "1.0")
    deactivate Bus

    par Entrega Push Asíncrona (Cola RabbitMQ)
        RMQ->>Wk: Consume desde "aerocache.webhooks.queue" (binding: booking.*)
        Wk->>Ext: POST Webhook URL (Header: X-Aerocache-Event: booking.confirmed)
        Wk->>RMQ: BasicAckAsync(deliveryTag)
    and Lectura Pull Incremental (Contrato v2)
        Ext->>DB: GET /api/v2/vuelos/eventos?after=evt-vue-previo
        DB-->>Ext: 200 OK (Lista ordenada de eventos nuevos con offset -05:00)
    end
```

### 🐇 Topología Desplegada en CloudAMQP (RabbitMQ en la Nube) y Cómo Inspeccionarla

El bus de eventos de producción se encuentra desplegado y conectado en vivo sobre **CloudAMQP (`leopard.lmq.cloudamqp.com` — Virtual Host: `yleyvkuv`)** mediante AMQPS (`TLS 1.2/1.3`), además de contar con soporte local en `docker-compose.yml` (`http://localhost:15672`, usuario `guest` / contraseña `guest`).

```mermaid
flowchart LR
    subgraph Productores["Productores (.NET 9)"]
        BS["BookingService"]
        PS["PostSaleService"]
        FS["FlightStatusService"]
    end

    subgraph CloudAMQP["CloudAMQP Broker (leopard.lmq.cloudamqp.com / vhost: yleyvkuv)"]
        EX{{"Topic Exchange: aerocache.events\n(Durable: true)"}}
        Q_WH[["Queue: aerocache.webhooks.queue\nBindings: booking.*, flight.*, postsale.*, checkin.*, ec.edu.epn.#"]]
        Q_HIST[["Queue: aerocache.events.history\nBinding: # (Copia de auditoría e inspección)"]]
    end

    subgraph Consumidores["Consumidores"]
        WK["WebhookDispatcherWorker (Render BackgroundService)"]
        UI["RabbitMQ Manager Web UI (Inspección de Payloads JSON)"]
    end

    BS & PS & FS -->|"PublishAsync (AMQPS)"| EX
    EX -->|"Enrutamiento por tópico"| Q_WH
    EX -->|"Copia de todos los eventos (#)"| Q_HIST
    Q_WH -->|"BasicConsumeAsync"| WK
    Q_HIST -.->|"Get Message(s)"| UI
```

#### 👀 Guía Rápida para Ver las Colas y Mensajes en CloudAMQP:
1. Ingresar a [CloudAMQP](https://customer.cloudamqp.com) con la cuenta de GitHub del repositorio (`di874` / `cevallosdiego231@gmail.com`), seleccionar la instancia y hacer clic en el botón verde **"RabbitMQ Manager"**.
2. **Pestaña `Exchanges`:**
   * Se visualiza el exchange **`aerocache.events`** (`type: topic`, `durable: true`) junto con sus métricas de publicación y sus reglas de enrutamiento (*Bindings*).
3. **Pestaña `Queues and Streams`:**
   * **`aerocache.webhooks.queue`**: Cola operativa consumida en tiempo real por `WebhookDispatcherWorker` para despachar notificaciones HTTP `POST` a los webhooks suscritos.
   * **`aerocache.events.history`**: Cola durable de auditoría vinculada con el comodín `#` que retiene una copia de cada evento emitido (`booking.confirmed`, `booking.ticket_issued`, `checkin.completed`, `booking.cancelled`, etc.).
   * Para inspeccionar el contenido JSON de los eventos dentro de RabbitMQ: hacer clic en **`aerocache.events.history`** $\rightarrow$ desplegar la sección **`Get messages`** $\rightarrow$ hacer clic en **`Get Message(s)`**.

---

## 🛡️ API Gateway y Reverse Proxy (Render Cloud Edge Proxy + Nginx + ASP.NET Core Pipeline)

El sistema implementa sus funciones de **API Gateway y Reverse Proxy** combinando tres niveles reales de infraestructura y código:

1. **En Producción Cloud (Render Edge Reverse Proxy / Cloudflare Ingress):**
   * Recibe todas las peticiones públicas en `https://apivuelosv1diegocevallos.onrender.com` (puerto `443`), realiza la **terminación TLS 1.3 (HTTPS)**, protección DDoS y balanceo de carga, y redirige el tráfico interno al contenedor Kestrel de `.NET` en el puerto dinámico `$PORT` (`Aerocache.API/Program.cs`).
2. **En Despliegue Multi-Contenedor Docker (`aerocache-web/nginx.conf`):**
   * Actúa como **Reverse Proxy / API Gateway** en el puerto `80`, sirviendo el portal SPA y enrutando transparentemente los prefijos `/search`, `/offers`, `/bookings`, `/flights`, `/webhooks` y `/swagger` hacia `http://aerocache-api:5200` con inyección de cabeceras `Host` y `X-Real-IP`.
3. **En el Pipeline de Borde de `Aerocache.API` (Application Gateway Middleware):**
   * **Enrutamiento Multi-Prefijo (URL Rewriting / Route Mapping):** Todos los controladores aceptan simultáneamente rutas de versión v2 (`/api/v2/vuelos/...`, `/api/v2/...`) y rutas directas (`/vuelos/...`, `/...`) para garantizar compatibilidad total con cualquier cliente de Booking.
   * **Autenticación y Seguridad OAuth 2.0 / API Key:** Gestión de tokens `Bearer` en `/oauth2/token` (`client_credentials`) y validación de `X-API-Key`.
   * **Transformación Global de Errores (RFC 7807):** `ProblemDetailsExceptionMiddleware` intercepta cualquier excepción de dominio y la estandariza en `application/problem+json`.

```mermaid
flowchart LR
    subgraph Clientes["Clientes y Canales Externos"]
        C1["Booking Central (Azure)"]
        C2["Portal Web SPA / Evaluador"]
        C3["Cliente SOAP Legacy"]
    end

    subgraph EdgeGateway["Capa 1: Edge Reverse Proxy"]
        RenderProxy["Render Cloud Reverse Proxy\n(TLS 1.3 HTTPS :443 -> HTTP :$PORT)"]
        NginxProxy["Nginx Reverse Proxy (Docker)\n(aerocache-web/nginx.conf :80 -> :5200)"]
    end

    subgraph AppGateway["Capa 2: ASP.NET Core Gateway Pipeline (Program.cs)"]
        CORS["CORS Policy Middleware (AllowAll)"]
        RFC7807["ProblemDetailsExceptionMiddleware (RFC 7807)"]
        Auth["OAuth2Controller (/oauth2/token) & X-API-Key"]
        Router["Enrutador Multi-Prefijo & Protocolo"]
    end

    subgraph Upstreams["Servicios Internos Enrutados"]
        U1["REST v2: /api/v2/vuelos/* y /vuelos/*"]
        U2["SOAP WSDL: /services/postsale.asmx"]
        U3["SPA Fallback: wwwroot/index.html"]
    end

    C1 & C2 & C3 --> RenderProxy & NginxProxy
    RenderProxy & NginxProxy --> CORS --> RFC7807 --> Auth --> Router
    Router --> U1 & U2 & U3
```

### 📍 Ubicación Exacta del API Gateway / Reverse Proxy en el Proyecto

| Componente de Gateway / Proxy | Archivo en el Repositorio | Función Principal |
| :--- | :--- | :--- |
| **Render Dynamic Port & Gateway Pipeline** | `Aerocache.API/Program.cs` (líneas 24–29 y 140–191) | Vincula el contenedor al Reverse Proxy de Render (`$PORT`), configura CORS, Swagger, endpoints SOAP y el fallback inteligente que distingue rutas de API (`/api`, `/vuelos`, `/oauth`) de rutas web. |
| **Nginx Reverse Proxy Config** | `aerocache-web/nginx.conf` (líneas 11–46) | Reglas `proxy_pass http://aerocache-api:5200` e inyección de cabeceras `Host` y `X-Real-IP` para despliegues con Docker Compose. |
| **Middleware Global de Errores (RFC 7807)** | `Aerocache.API/Middleware/ProblemDetailsExceptionMiddleware.cs` | Intercepta excepciones en el borde de la API y devuelve respuestas formales `ProblemDetailsDto` (`400`, `404`, `409`, `410`, `422`). |
| **Gateway de Autenticación OAuth 2.0** | `Aerocache.API/Controllers/OAuthController.cs` | Emite tokens JWT bajo el flujo `client_credentials` en `/oauth2/token` y `/oauth/token`. |

---

## 📱 Reto 3 — App Móvil Nativa en Microsoft .NET MAUI (`Aerocache.Maui`)

El frontend del cliente final ha sido migrado y optimizado para celular en **Microsoft .NET MAUI (.NET 9 Multi-platform App UI)** con controles nativos **XAML + MVVM**, cumpliendo punto por punto la guía del Reto 3 (diseño móvil a `360 px`, protección contra doble cobro, cancelación en 2 pasos, sesión cifrada y generación automática de APK Android en GitHub Actions) **sin modificar el backend ni los contratos v2**.

📦 **Enlace fijo del APK Android (GitHub Actions Release):**  
[`https://github.com/di874/APIVUELOSV1DIEGOCEVALLOS/releases/download/apk-latest/aerocache-maui-android.apk`](https://github.com/di874/APIVUELOSV1DIEGOCEVALLOS/releases/download/apk-latest/aerocache-maui-android.apk)

### ✅ Cumplimiento de Reglas del Reto 3 (`Aerocache.Maui`)
- **Diseño Móvil Responsivo (`< 600 px` y `360 px`):** Barra de navegación inferior fija (`Inicio`, `Reservas`, `Estado`, `Cuenta`), diseño de 1 columna sin anchos fijos grandes, respeto de barra de estado (`UseSafeArea` + `WindowCompat.SetDecorFitsSystemWindows`), ajuste a letra grande (`WordWrap`) y botones principales `>= 48 px` fijados abajo.
- **Protección de Dinero y Datos del Cliente:**
  - **Una sola `Idempotency-Key` por compra (`buy-{holdId}`)** reutilizada en todos los reintentos de pago para evitar doble cobro.
  - **Cancelación en 2 pasos:** `GET /vuelos/bookings/{id}/cancellation-quote` $\rightarrow$ muestra cotización real $\rightarrow$ `POST /vuelos/bookings/{id}/cancel` con `quoteId`, y solo marca "Cancelada" cuando el servidor confirma `status == "CANCELLED"`.
  - **Privacidad en Mis Reservas:** nunca solicita listas sin filtro; filtra exclusivamente por el correo del usuario autenticado o búsqueda explícita por `PNR + Apellido`.
  - **Sesión cifrada (`SecureStorage.Default`):** Android Keystore / Windows DPAPI (nunca texto plano, sin llaves secretas en el APK).
- **Contrato de Vuelos v2:**
  - Mapa de asientos jerárquico (`cabins -> rows -> seats`) adaptable a `360 px` y soporte multi-pasajero (`assignedSeats` por pasajero).
  - Reemplazo de `holdId` al bloquear asientos (liberando el hold anterior con `DELETE`).
  - Pases de abordar multi-pasajero emparejados por `passengerId` con campos `seat`, `barcode`, `boardingGroup` y `gate`.
  - Selección explícita por `fareBrand` (`Light`, `Plus`, `Top`) y código de soporte (`X-Correlation-Id`) visible y copiable en todo error.
- **CI/CD Android APK Automático:** Workflow [`.github/workflows/build-maui-apk.yml`](.github/workflows/build-maui-apk.yml) que ejecuta las 57 pruebas automatizadas, compila y firma el APK en `ubuntu-latest` y lo publica en el enlace fijo `apk-latest`.

```mermaid
flowchart LR
    subgraph MAUI["Aerocache.Maui (.NET MAUI Nativo - XAML + MVVM)"]
        V_Search["Tab 1: Inicio\n(UIO / GYE / CUE + Tarifas Light, Plus, Top)"]
        V_SeatMap["Overlay: Mapa A320 (360px Safe)\n(Filas 1-3 Premium | Filas 4-24 Economy)"]
        V_Checkout["Overlay: Checkout Multi-Pasajero\n(Idempotency-Key única + Emisión PNR y Boleto 045)"]
        V_Bookings["Tab 2: Reservas (Filtrado)\n(Check-in, Pases por passengerId, Cancelación 2 pasos)"]
        V_Status["Tab 3: Estado en Vivo\n(Horarios -05:00, Puerta y Terminal)"]
        V_Account["Tab 4: Cuenta\n(Login/Registro + SecureStorage + Switch Render/Local)"]
        VM["MainViewModel (MVVM DataBinding)"]
        Client["AerocacheApiClient (HttpClient + X-Correlation-Id)"]
    end

    subgraph Backend["Backend AEROCACHE (Intacto - Contrato v2)"]
        Render["🌐 Producción: https://apivuelosv1diegocevallos.onrender.com"]
        Local["💻 Localhost: http://localhost:5200"]
    end

    V_Search & V_SeatMap & V_Checkout & V_Bookings & V_Status & V_Account <--> VM
    VM --> Client
    Client -->|"REST JSON (Contrato v2)"| Render & Local
```

### 📍 Estructura del Proyecto `Aerocache.Maui`

| Archivo en `Aerocache.Maui` | Rol en la Arquitectura .NET MAUI |
| :--- | :--- |
| `Aerocache.Maui/Aerocache.Maui.csproj` | Proyecto `.NET MAUI` (`UseMaui=true`) para Android (`net9.0-android`) y Windows Desktop (`net9.0-windows10.0.19041.0`) con íconos SVG y SplashScreen. |
| `Aerocache.Maui/MainPage.xaml` | Interfaz móvil nativa XAML con barra inferior, diseño a 1 columna (`< 600 px`), grilla A320 flexible, acciones fijadas abajo y banner de errores con código de soporte. |
| `Aerocache.Maui/ViewModels/MainViewModel.cs` | ViewModel MVVM con idempotencia única por compra, selección multi-pasajero, emparejamiento de pases por `passengerId` y cancelación en 2 pasos verificada en servidor. |
| `Aerocache.Maui/Services/AerocacheApiClient.cs` | Cliente HTTP v2 con trazabilidad `X-Correlation-Id` en cada petición, sin secretos incrustados, apuntando a Render Cloud (con switch a `localhost:5200`). |
| `Aerocache.Maui/Services/SecureSessionStore.cs` | Persistencia cifrada de sesión usando `SecureStorage.Default` (Android Keystore / Windows DPAPI). |
| `.github/workflows/build-maui-apk.yml` | Pipeline CI/CD que compila/firma el APK Android y lo publica en `releases/download/apk-latest/aerocache-maui-android.apk`. |
| `Ejecutar-Aerocache-MAUI.bat` | Lanzador directo de escritorio en 1 clic para ejecutar la aplicación nativa de Windows. |

---

## 🧭 Mapa Maestro: ¿Dónde Encontrar Cada Componente en el Repositorio?

Tabla de navegación rápida para ubicar exactamente cada tema del curso (Semanas 6–16), cada patrón de integración y cada entregable del Reto 2 y Reto 3:

| Tema / Componente | ¿Dónde está en el proyecto? (Ruta exacta) | Qué demuestra / Cómo verificarlo |
| :--- | :--- | :--- |
| **Interoperabilidad REST OpenAPI v2** | `vuelos-openapi-v2.yaml` y `Aerocache.API/Controllers/*` | Contrato OpenAPI 3.0 en `/swagger`, multi-prefijo (`/vuelos/*` y `/api/v2/vuelos/*`), RFC 7807 en `ProblemDetailsExceptionMiddleware.cs`. |
| **Interoperabilidad SOAP Legacy (WSDL)** | `Aerocache.API/Soap/PostSaleSoapService.cs` y `Aerocache.API/Program.cs` (L159–160) | Endpoint WSDL vivo en `/services/postsale.asmx?wsdl` compartiendo la misma capa de negocio que REST. |
| **Service Bus / RabbitMQ (CloudAMQP)** | `Aerocache.Business/Services/RabbitMqEventBus.cs` y `Aerocache.API/Workers/WebhookDispatcherWorker.cs` | Topic Exchange `aerocache.events`, cola operativa `aerocache.webhooks.queue` y cola de auditoría `aerocache.events.history` en CloudAMQP (`leopard.lmq.cloudamqp.com`). |
| **API Gateway / Reverse Proxy** | `Aerocache.API/Program.cs` (Render Edge `$PORT`) y `aerocache-web/nginx.conf` (Docker Nginx) | Terminación TLS 1.3 en Render, proxy reverso Nginx, CORS, OAuth 2.0 (`/oauth2/token`) y manejo global de errores. |
| **Integración de Datos (4 Esquemas + Outbox)** | `Aerocache.DataAccess/Context/AerocacheDbContext.cs` y `Aerocache.Business/Services/VuelosService.cs` | Esquemas `flights`, `offers`, `bookings`, `events` en Supabase PostgreSQL + feed incremental CloudEvents v1.0 en `GET /api/v2/vuelos/eventos?after=`. |
| **Resiliencia: Caché + Pool de Conexiones** | `Aerocache.DataAccess/DependencyInjection.cs` y `Aerocache.Business/Services/FlightSearchService.cs` | Pool Npgsql (`MaxPoolSize=30`, `KeepAlive=30`, `EnableRetryOnFailure`) + `IMemoryCache` con invalidación atómica (`Interlocked.Increment`). |
| **Resiliencia: Idempotencia y Antidoble Cobro** | `Aerocache.Business/Services/HoldService.cs`, `BookingService.cs` y `Aerocache.Maui/ViewModels/MainViewModel.cs` | Tabla `RegistrosIdempotencia` + clave única `buy-{holdId}` preservada en todos los reintentos de pago del celular. |
| **Resiliencia: Cancelación en 2 Pasos** | `Aerocache.Business/Services/PostSaleService.cs` y `Aerocache.Maui/Services/AerocacheApiClient.cs` | `GET .../cancellation-quote` $\rightarrow$ `POST .../cancel` con `quoteId` real + reconsulta `GET` para confirmar `status == CANCELLED`. |
| **Homologación Horaria Ecuador (`-05:00`)** | `Aerocache.Business/Helpers/EcuadorTimeHelper.cs` | Todas las fechas ISO-8601 (`search`, `hold`, `bookings`, `tickets`, `eventos`) con offset `-05:00`. |
| **Seguridad Móvil (`SecureStorage`) y OAuth 2.0** | `Aerocache.Maui/Services/SecureSessionStore.cs` y `Aerocache.API/Controllers/OAuthController.cs` | Sesión móvil cifrada (Android Keystore / Windows DPAPI), cero llaves secretas en el APK y OAuth2 `client_credentials` B2B. |
| **App Móvil Nativa Microsoft .NET MAUI (Reto 3)** | `Aerocache.Maui/` (`MainPage.xaml`, `MainViewModel.cs`, `AerocacheApiClient.cs`) en rama `maui-apk-reto3` | Diseño móvil `< 600 px` / `360 px`, barra inferior (`Inicio`, `Reservas`, `Estado`, `Cuenta`), mapa A320 flexible, pases por `passengerId` y `Código de soporte: X-Correlation-Id`. |
| **Pruebas Automatizadas (57 Tests)** | `Aerocache.Tests/` (`Unit/`, `Integration/`, `E2E/`, `MauiReto3ContractTests.cs`) | Ejecutar con `dotnet run --project Aerocache.Tests/Aerocache.Tests.csproj` (57/57 passing). |
| **Pipeline CI/CD APK Android y Keep-Alive** | `.github/workflows/build-maui-apk.yml` y `.github/workflows/supabase-keep-alive.yml` | Compilación y firma del APK en GitHub Actions + cron de mantenimiento activo de Supabase/Render. |

---

## 🏛️ Estructura Completa del Repositorio

```text
Aerocache/
├── Aerocache.sln                             # Solución principal Visual Studio 2022
├── docker-compose.yml                        # Orquestación multi-contenedor (API + Web)
├── Dockerfile                                # Imagen de despliegue en la nube (Render)
│
├── Aerocache.API/                            # CAPA 1: Presentación, Seguridad y Workers
│   ├── Controllers/
│   │   ├── VuelosController.cs               # /api/v2/vuelos, /health, /eventos, /promociones/contrato
│   │   ├── SearchController.cs               # POST /vuelos/search (One-Way y Round-Trip)
│   │   ├── OffersController.cs               # GET /seatmap, POST/GET/DELETE /offers/hold
│   │   ├── BookingsController.cs             # POST/GET /bookings, /tickets, PUT /seats
│   │   ├── PostSaleController.cs             # Check-in, Boarding Passes, Cancelación, Maletas, Cambio Fecha
│   │   ├── FlightsController.cs              # GET/PATCH /flights/{flightNumber}/status
│   │   ├── OAuthController.cs                # POST /oauth2/token y /oauth/token (OAuth2 + JWT)
│   │   ├── WebhooksController.cs             # Suscripciones y recepción de Webhooks
│   │   └── AdminController.cs                # Panel administrativo y métricas operativas
│   ├── Middleware/
│   │   └── ProblemDetailsExceptionMiddleware.cs # Estandarización de errores RFC 7807
│   ├── Soap/
│   │   └── PostSaleSoapService.cs            # Servicio SOAP WSDL (/services/postsale.asmx)
│   └── Workers/
│       └── WebhookDispatcherWorker.cs        # Consumidor en segundo plano de RabbitMQ
│
├── Aerocache.Business/                       # CAPA 2: Lógica de Dominio y Contratos
│   ├── DTOs/
│   │   └── OpenApiDtos.cs                    # DTOs OpenAPI v2 + PaymentReferenceJsonConverter
│   ├── Helpers/
│   │   ├── EcuadorTimeHelper.cs              # Normalización ISO-8601 a UTC-05:00 (Ecuador)
│   │   └── FlightStatusCalculator.cs         # Cálculo dinámico de estado operativo del vuelo
│   ├── Interfaces/                           # Contratos de servicios e IEventBus
│   └── Services/
│       ├── FlightSearchService.cs            # Motor de búsqueda + SeatMap con caché atómica
│       ├── HoldService.cs                    # Bloqueo temporal, validación de cabina A320 e idempotencia
│       ├── BookingService.cs                 # Confirmación de reserva, PNR, tickets e idempotencia
│       ├── PostSaleService.cs                # Check-in, pases de abordar, cambios y reembolsos
│       ├── VuelosService.cs                  # Telemetría de salud y cursor de eventos CloudEvents
│       └── RabbitMqEventBus.cs               # Publicador de eventos RabbitMQ + Outbox PostgreSQL
│
├── Aerocache.DataManagement/                 # CAPA 3: Repositorios y Unidad de Trabajo
│   ├── Interfaces/                           # IGenericRepository<T>, IUnitOfWork
│   └── Repositories/                         # GenericRepository<T>, UnitOfWork
│
├── Aerocache.DataAccess/                     # CAPA 4: Persistencia Relacional (EF Core)
│   ├── Context/
│   │   └── AerocacheDbContext.cs             # Mapeo a 4 esquemas: flights, offers, bookings, events
│   ├── Entities/
│   │   └── Entities.cs                       # Vuelo, TarifaCabina, BloqueoTemporal, Reserva, Boleto, EventoPublicado
│   └── Seed/
│       └── AerocacheDataSeeder.cs            # Semillado inicial de rutas UIO, GYE, CUE
│
├── Aerocache.Maui/                           # CAPA MÓVIL RETO 3: App Nativa Microsoft .NET MAUI (XAML + MVVM)
│   ├── MainPage.xaml                         # UI móvil 360px con barra inferior, mapa A320, checkout y pases QR
│   ├── ViewModels/MainViewModel.cs           # MVVM: Idempotency-Key única, cancelación 2 pasos, pases por passengerId
│   ├── Services/AerocacheApiClient.cs        # Cliente HTTP v2 con X-Correlation-Id y filtro privado de reservas
│   ├── Services/SecureSessionStore.cs        # Sesión cifrada con SecureStorage.Default (sin texto plano)
│   ├── Models/MauiModels.cs                  # Modelos v2 (cabins->rows->seats, seat/barcode, CancellationQuote)
│   ├── Properties/launchSettings.json        # Perfiles de ejecución para Visual Studio 2022
│   └── Platforms/                            # Configuración nativa Android (StatusBar/SafeArea) y Windows (WinUI 3)
│
├── .github/workflows/                        # PIPELINES CI/CD
│   ├── build-maui-apk.yml                    # Compilación, firma y publicación del APK Android en apk-latest
│   └── supabase-keep-alive.yml               # Mantenimiento activo automático de Supabase y Render
│
└── Aerocache.Tests/                          # SUITE AUTOMATIZADA DE PRUEBAS (57 Tests)
    ├── Unit/                                 # Pruebas unitarias de servicios, controladores, fixes y MauiReto3ContractTests
    ├── Integration/                          # Pruebas de integración HTTP + Base de datos en memoria
    └── E2E/                                  # Flujos completos de pasajero y contención concurrente
```

---

## 🔍 Auditorías Técnicas Realizadas (Registro de Ingeniería y Calidad)

Durante la integración con el ecosistema **Booking Prototipo**, se ejecutaron **6 auditorías técnicas** (combinando inspección de trazas en base de datos, pruebas de carga y pruebas de contrato automatizadas), cuyos hallazgos y soluciones quedaron incorporados en producción:

### Auditoría 1: Rendimiento y Concurrencia en Mapa de Asientos (`SeatMap`) y Conexiones a Base de Datos
* **Hallazgo:** En condiciones normales el mapa de asientos respondía en ~1 s, pero bajo ráfagas concurrentes de consultas la latencia subía entre 13 y 33 s por agotamiento momentáneo de conexiones hacia Supabase.
* **Solución Implementada:**
  1. Se configuró el pool de conexiones Npgsql en `Aerocache.DataAccess/DependencyInjection.cs` con `MinPoolSize=2`, `MaxPoolSize=30`, `KeepAlive=30` y `EnableRetryOnFailure`.
  2. En `FlightSearchService.GetSeatMapAsync` se optimizaron las consultas a base de datos utilizando `.AsNoTracking()` y proyecciones `.Select(...)` ligeras (trayendo únicamente los números de asiento y estados en lugar de grafos completos de entidades).
  3. Se incorporó caché en memoria (`IMemoryCache`) de 3 segundos con **invalidación atómica inmediata** (`FlightSearchService.InvalidateSeatMapCache()`) cada vez que se crea/libera un hold o se confirma una reserva.
* **Resultado:** Latencia en ráfagas concurrentes reducida de **>13 000 ms a <15 ms** (en caché) y **<180 ms** (en consulta fría), manteniendo reflejo instantáneo de asientos `HELD` $\leftrightarrow$ `AVAILABLE`.

---

### Auditoría 2: Validación Física del Mapa de Aeronave (Airbus A320)
* **Hallazgo:** Pruebas de estrés enviaron asientos inexistentes como `99Z` en `POST /offers/hold`, los cuales eran aceptados sin validar contra la geometría real del avión.
* **Solución Implementada:**
  * En `HoldService.IsValidAircraftSeat` se incorporó la validación estricta contra la configuración de cabina del **Airbus A320** (filas `1` a `24`, columnas `A` a `F`).
  * Cualquier asiento fuera de rango (`99Z`, `0A`, `25A`, `12G`) es rechazado inmediatamente con **HTTP `400 Bad Request`** (`code: "VALIDATION_FAILED"` y detalle explícito en formato RFC 7807).
  * En `BookingService.CreateBookingAsync`, la asignación automática respeta la cabina contratada: filas `1–3` para `PREMIUM_ECONOMY` y filas `4–24` para `ECONOMY`.

---

### Auditoría 3: Idempotencia Estricta en `POST /offers/hold` y Ciclo de Re-Hold con `assignedSeats`
* **Hallazgo:** Como Booking utiliza una credencial compartida para múltiples compradores y realiza un nuevo `POST /offers/hold` con `assignedSeats` (enviando un `Idempotency-Key` nuevo) antes de ejecutar `DELETE /offers/hold/{anterior}`, reutilizar el `holdId` por usuario o sesión provocaba que el `DELETE` del hold previo dejara en estado `RELEASED` el hold activo del comprador.
* **Solución Implementada (`HoldService.CreateHoldAsync`):**
  1. **Cada `POST /offers/hold` con un `Idempotency-Key` nuevo crea siempre un hold nuevo (`201 Created` y `holdId` nuevo).**
  2. **Solo cuando se repite exactamente el mismo `Idempotency-Key`** se devuelve `200 OK` (`Idempotent-Replayed: true`) con el hold existente.
  3. Si dentro de una misma compra (`X-Correlation-Id`) se rehace el hold con `assignedSeats`, se liberan los asientos del hold previo de esa misma compra para evitar falsos `409 SEAT_TAKEN`, emitiendo un `holdId` nuevo que permanece `HELD` cuando Booking elimina el hold anterior con `DELETE`.

---

### Auditoría 4: Compatibilidad Polimórfica de Referencia de Pago (`PaymentReference`)
* **Hallazgo:** Distintos flujos del integrador enviaban la referencia de pago en estructuras JSON variables (`payment.paymentReference`, `payment.reference`, `payment.transactionId`, string directo en `payment` o `paymentReference` en la raíz del request).
* **Solución Implementada (`OpenApiDtos.cs`):**
  * Se construyó el convertidor personalizado `PaymentReferenceJsonConverter` junto con el método `BookingRequest.GetEffectivePaymentReference()`, capaz de deserializar sin error cualquiera de las variantes manteniendo intacta la validación antifraude `422 AMOUNT_MISMATCH`.

---

### Auditoría 5: Homologación Integral de Zona Horaria de Ecuador (`UTC-05:00`)
* **Hallazgo:** Los servidores cloud operan en UTC (`+00:00`), mientras que los vuelos domésticos de Ecuador (`UIO`, `GYE`, `CUE`) deben expresarse en hora oficial de Ecuador (`-05:00`).
* **Solución Implementada (`EcuadorTimeHelper.cs`):**
  * Se unificó el formateo ISO-8601 con offset `-05:00` en **todos los puntos del contrato simultáneamente**: búsqueda (`departure.at`, `arrival.at`), holds (`expiresAt`), reservas (`createdAt`, `updatedAt`), boletos (`issuedAt`) y eventos (`time` / `occurredAt`).

---

### Auditoría 6: Pruebas Automatizadas de Contrato, Integración y End-to-End (57/57 Passing)
* Se construyó el proyecto `Aerocache.Tests` con **57 pruebas automatizadas** divididas en:
  * **40 Pruebas Unitarias (`BookingServiceUnitTests`, `BookingsControllerUnitTests`, `FeedbackFixesUnitTests`, `MauiReto3ContractTests`):** Validan asientos inválidos (`99Z`), idempotencia por `Idempotency-Key` (incluyendo reintento único anti-doble cobro en compras móviles), rehacer hold con `assignedSeats`, aislamiento multi-tenant por `X-User-Id`, offset `-05:00`, caché de `SeatMap`, selección explícita por `fareBrand`, emparejamiento de pases por `passengerId` y cancelación en 2 pasos (`quote` $\rightarrow$ `cancel`).
  * **14 Pruebas de Integración (`BookingsIntegrationTests`):** Validan el pipeline HTTP completo con base de datos SQLite In-Memory, rutas multi-prefijo (`/bookings`, `/vuelos/bookings`, `/api/v2/bookings`, `/api/v2/vuelos/bookings`) y respuestas RFC 7807 (`400`, `404`, `409`, `410`, `422`).
  * **3 Pruebas E2E (`BookingsE2ETests`):** Simulan el viaje completo del pasajero y la contención concurrente entre dos clientes intentando reservar el mismo asiento (`409 SEAT_TAKEN`).

Para ejecutar toda la suite de pruebas:
```powershell
dotnet run --project Aerocache.Tests/Aerocache.Tests.csproj
```

---

### Auditoría 7: Migración del Frontend del Cliente Final a Microsoft .NET MAUI (Reto 3) y Verificación E2E en Producción
* **Alcance:** Migración 100% frontend en rama dedicada `maui-apk-reto3` **sin alterar una sola línea del backend ni del contrato v2**.
* **Hallazgos Corregidos en el Cliente Móvil:**
  1. **Responsividad a `360 px`:** Se reemplazó la cabecera de escritorio y la grilla fija de `446 px` por barra de navegación inferior (`Inicio`, `Reservas`, `Estado`, `Cuenta`), layout de 1 columna (`< 600 px`), botones `>= 48 px` fijados abajo y grilla A320 con columnas flexibles (`*,*,*,28,*,*,*`).
  2. **Protección de Dinero y Datos:** Se fijó una sola `Idempotency-Key` por compra (`buy-{holdId}`), se implementó cancelación en 2 pasos verificada contra servidor (`GET cancellation-quote` $\rightarrow$ `POST cancel` $\rightarrow$ `GET booking`), se prohibieron listados sin filtro en *Mis Reservas* y se cifró la sesión con `SecureStorage.Default`.
  3. **Emparejamiento de Pases de Abordar y Trazabilidad:** Se corrigió la lectura a los campos reales del contrato v2 (`seat`, `barcode`, `boardingGroup`, `gate`) emparejados por `passengerId` y se agregó `Código de soporte: X-Correlation-Id` copiable en cada error.
  4. **Incidencias de Compilación Windows/MAUI Resueltas:** Se habilitó `WindowsAppSDKSelfContained=true` (solucionando el cierre `0xc0000374`), se agregó la guarda `VCInstallPath32/64` para evitar `MSB4018` (`GetLatestMSVCVersion`) en Visual Studio 2022 sin C++ y se fijó `Microsoft.Maui.Controls` en `9.0.120`.
* **Prueba Real de Extremo a Extremo en Render (con limpieza al final):** `Search (fareBrand=Plus)` $\rightarrow$ `SeatMap (cabins->rows->seats)` $\rightarrow$ `Hold (201)` $\rightarrow$ `Booking + Retry idempotente (201 y luego 200 con mismo PNR AC2253X, cero doble cobro)` $\rightarrow$ `Mis Reservas filtrado` $\rightarrow$ `Check-in + Boarding Pass` $\rightarrow$ `Cancelación 2 pasos (QTE-55D0882C -> status: CANCELLED)` **100% verificado**.

---

## 🔐 Credenciales de Integración B2B (Contrato v2)

* **Base URL Producción:** `https://apivuelosv1diegocevallos.onrender.com`
* **Prefijo API v2:** `https://apivuelosv1diegocevallos.onrender.com/api/v2/vuelos`
* **OAuth 2.0 Token Endpoint:** `POST https://apivuelosv1diegocevallos.onrender.com/oauth2/token`
  * `grant_type`: `client_credentials`
  * `client_id`: `NODE_VUE_EQ10`
  * `client_secret`: `vuelos_sec_8e2723badb7ff635d6edefa295181d9af`
* **API Key Alternativa:** Header `X-API-Key: bk_live_vuelos_eq10_4c2076947caa1cd76ff2cad83b719bab`

---

## 📡 Catálogo de Endpoints (Contrato OpenAPI v2)

| Método | Ruta (`/api/v2/vuelos/...` o `/vuelos/...`) | Descripción |
| :---: | :--- | :--- |
| `GET` | `/health` | Estado operativo del nodo, latencia de BD y métricas. |
| `POST` | `/search` | Búsqueda de vuelos domésticos (`UIO`, `GYE`, `CUE`) ida o ida y vuelta. |
| `GET` | `/offers/{offerId}/seatmap` | Mapa de asientos Airbus A320 (`PREMIUM_ECONOMY` filas 1–3, `ECONOMY` filas 4–24). |
| `POST` | `/offers/hold` | Crea un nuevo bloqueo temporal (`201 Created`) o devuelve el existente si se repite `Idempotency-Key` (`200 OK`). |
| `GET` | `/offers/hold/{holdId}` | Consulta estado (`HELD`, `RELEASED`, `CONSUMED`, `EXPIRED`) y segundos restantes. |
| `DELETE` | `/offers/hold/{holdId}` | Libera el hold (`204 No Content` idempotente; `409` si ya fue `CONSUMED`). |
| `POST` | `/bookings` | Confirma la reserva, genera PNR (`ACXXXX`), emite e-tickets (`045-...`) y publica eventos. |
| `GET` | `/bookings` | Lista reservas filtrando por `pnr`, `status`, `email`, `lastName` o `X-User-Id`. |
| `GET` | `/bookings/{bookingId}` | Obtiene el detalle completo de la reserva, itinerarios, pasajeros y boletos. |
| `PUT` | `/bookings/{bookingId}/seats` | Cambio postventa de asientos asignados. |
| `POST` | `/bookings/{bookingId}/check-in` | Realiza el check-in digital y genera tarjetas de embarque. |
| `POST` | `/bookings/{bookingId}/cancel` | Cancela la reserva, libera asientos y emite evento `booking.cancelled`. |
| `GET` | `/eventos` | Feed incremental de eventos CloudEvents v1.0 ordenado con cursor `?after=`. |
| `GET/PATCH` | `/flights/{flightNumber}/status` | Consulta y actualización de estado operativo de vuelo en tiempo real. |
