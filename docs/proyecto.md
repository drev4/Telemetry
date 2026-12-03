# Telemetría para Suzuki LTZ 400 (2004) — proyecto de portfolio

Dec 3, 2026 · @Diego Revuelta

## Resumen

El proyecto es un sistema de telemetría completo para tu Suzuki LTZ 400 de 2004: un dispositivo en el quad lee sensores, guarda todo en una tarjeta SD, lo envía por MQTT y una plataforma propia (.NET + TimescaleDB + React) lo convierte en avisos de mantenimiento, alertas y análisis de cada salida. Cuesta unos 150–250 € en hardware y se hace en unas 14 semanas a ritmo de 8–10 horas por semana.

**Por qué es buen portfolio:** tiene la misma arquitectura que un sistema IIoT de planta (dispositivo en el borde, MQTT, series temporales, dashboard en tiempo real y detección de anomalías), pero con datos reales y hardware físico. Sustituye a la "mini planta" simulada del plan de 6 meses.

**Por qué es útil de verdad:** tu LTZ 400 es de carburador y no tiene electrónica que dar datos, así que todo lo que sepas de ella saldrá de este sistema. Además, dos puntos débiles conocidos del modelo se pueden vigilar con sensores: los fallos del estator o del regulador (que se ven en la tensión de la batería) y las grietas en el chasis por uso duro (que se relacionan con los impactos que mide el acelerómetro).

## Casos de uso

Cuatro funciones justifican el proyecto. Las dos primeras son el núcleo; las otras dos se añaden cuando lo básico funciona.

| Función | Qué te da | Datos que usa | Prioridad |
| --- | --- | --- | --- |
| Mantenimiento según uso real | Aviso de cambio de aceite, filtro de aire, bujía y holgura de válvulas por horas de motor y carga, no por calendario | RPM, horas de motor, temperaturas | Alta |
| Alertas de salud | Aviso de sobrecalentamiento, de batería que no carga (fallo de estator o regulador) y de impactos fuertes | Temperaturas, tensión de batería, acelerómetro | Alta |
| Análisis de salidas | Repetición en el mapa con velocidad, RPM, acelerador, fuerzas G y suspensión; comparación entre vueltas | GPS, IMU, RPM, acelerador, suspensión | Media |
| Localizador antirrobo | Posición en el móvil y aviso si el quad se mueve con el contacto quitado | GPS, acelerómetro, 4G | Baja (opcional) |

## Arquitectura

&#91;embedded content: arquitectura · del quad al dashboard\]

El ESP32 escribe siempre primero en la SD y envía después, así que una salida sin cobertura no pierde datos: se sube por WiFi al volver a casa, y el servidor la procesa igual que si hubiera llegado en tiempo real.

## Qué medir

Como el quad es de carburador (Mikuni BSR36, encendido CDI), no hay centralita que dé datos: cada señal necesita su propio sensor. La tabla va de lo imprescindible a lo opcional.

| Señal | Sensor recomendado | Dónde va en el quad | Conexión al ESP32 | Frecuencia | Fase |
| --- | --- | --- | --- | --- | --- |
| RPM | Pinza inductiva en el cable de bujía + optoacoplador (PC817) | Alrededor del cable de alta tensión | Entrada digital con interrupción | Cada chispa, se promedia a 20 Hz | 1 |
| Tensión de batería | Divisor resistivo (100k/22k) + diodo zener de protección | En la línea de 12 V tras el contacto | ADC | 1 Hz | 1 |
| Temperatura de motor | Termopar tipo K con arandela bajo un tornillo de culata, o NTC en manguito de radiador | Culata o manguito de salida del radiador | MAX31855 (SPI) o ADC | 1 Hz | 1 |
| Temperatura de escape (EGT) | Termopar tipo K con abrazadera | Colector, unos 10 cm tras la culata | MAX31855 (SPI) | 2 Hz | 1 |
| Posición GPS y velocidad | Módulo u-blox NEO-M9N con antena activa | Antena con vista al cielo, bajo el guardabarros delantero o el asiento | UART | 10 Hz | 1 |
| Fuerzas G e inclinación | IMU BNO085 o ICM-42688 | Dentro de la caja, atornillada rígida al chasis | I2C / SPI | 100 Hz | 1 |
| Acelerador | Potenciómetro rotativo o sensor hall en la leva del acelerador | Manillar, junto al puño | ADC | 50 Hz | 2 |
| Velocidad de rueda | Sensor hall + imán en el disco de freno o el buje trasero | Pinza o eje trasero | Entrada digital con interrupción | Por pulso, a 20 Hz | 2 |
| Recorrido de suspensión | Potenciómetros lineales (75–150 mm) | En paralelo a los amortiguadores | ADC (ADS1115 si hace falta más precisión) | 200 Hz | 3 |
| Temperatura de aceite | NTC en el tapón del depósito (es cárter seco) | Tapón de llenado del depósito de aceite | ADC | 1 Hz | 3 |
| Marcha engranada | Cálculo: relación entre RPM y velocidad de rueda | Software, sin sensor | — | — | 2 |

Antes de comprar, revisa en el manual de taller (Clymer 2003–2008) si tu unidad trae sensor de velocidad para el velocímetro: si existe, puedes leer su señal en lugar de montar el sensor hall.

## Lista de compra

La fase 1 cuesta unos 120–150 € y ya da un sistema útil; todo el proyecto queda en unos 200–250 €. Son precios aproximados de tiendas de electrónica y de AliExpress o Amazon, sin contar herramientas.

| Componente | Para qué | Precio aprox. | Fase |
| --- | --- | --- | --- |
| ESP32-S3 (placa con PSRAM, 8–16 MB flash) | Cerebro del sistema, WiFi incluido | 10–15 € | 1 |
| Módulo GPS u-blox NEO-M9N + antena activa | Posición y velocidad a 10 Hz | 25–40 € | 1 |
| IMU BNO085 | Fuerzas G, inclinación, impactos | 15–25 € | 1 |
| 2 × MAX31855 + 2 termopares tipo K | Temperatura de motor y de escape | 15–25 € | 1 |
| Pinza inductiva de RPM + optoacoplador PC817 | Leer RPM sin tocar el encendido | 5–15 € | 1 |
| Módulo microSD + tarjeta industrial 16–32 GB | Guardar todo aunque no haya conexión | 10–15 € | 1 |
| Convertidor 12 V → 5 V automoción (con protección de picos) | Alimentación limpia | 8–15 € | 1 |
| Caja estanca IP67 + prensaestopas + conectores sellados (Deutsch DT o similares) | Proteger contra agua, barro y vibraciones | 20–35 € | 1 |
| Cable apantallado, fusibles, termorretráctil, bridas | Cableado | 15–20 € | 1 |
| Sensor hall + imán de neodimio | Velocidad de rueda | 5–10 € | 2 |
| Potenciómetro o sensor hall de acelerador | Posición del acelerador | 5–15 € | 2 |
| 2–4 potenciómetros lineales + ADS1115 | Recorrido de suspensión | 40–80 € | 3 |
| NTC para el tapón del aceite | Temperatura de aceite | 10–15 € | 3 |
| Módulo 4G (SIM7600) + SIM de datos | Tiempo real y antirrobo | 30–45 € + cuota | Opcional |

## Instalación en el quad

La regla es que el sistema solo lee: no se corta ni se empalma nada del encendido ni de la alimentación de combustible, y todo se puede desmontar dejando el quad como estaba.

### Alimentación

- Toma los 12 V de un punto que solo tenga corriente con el contacto puesto (por ejemplo, la línea de luces o un relé nuevo activado por el contacto), con su propio fusible de 2–3 A.
- Pon el convertidor de automoción entre los 12 V y el ESP32: el sistema eléctrico de un quad tiene picos que queman un regulador barato.
- Añade un condensador grande (1000–2200 µF) o una pequeña batería LiPo para que el ESP32 cierre bien el archivo de la SD cuando quitas el contacto.
- Si algún día quieres el antirrobo, necesitarás alimentación permanente desde la batería con un modo de bajo consumo, para no descargarla.

### Caja y ubicación

- Caja IP67 bajo el asiento o detrás de la placa portanúmero trasera, lejos del escape.
- Fíjala con silentblocks de goma para filtrar la vibración del monocilíndrico, pero la IMU debe ir rígida al chasis (en una placa propia atornillada), o medirás la vibración de la caja en vez del movimiento del quad.
- Todos los cables entran por prensaestopas, con conectores sellados para poder desmontar sensores.

### Sensores

- **RPM:** la pinza rodea el cable de bujía sin tocarlo. Su señal pasa por el optoacoplador para aislar el ESP32 del ruido del encendido.
- **Temperaturas:** termopar del escape con abrazadera inoxidable en el colector; el del motor, con arandela bajo un tornillo de la culata. Los cables de termopar, lejos del cable de bujía.
- **GPS:** antena con vista al cielo y separada al menos 10 cm de la caja del ESP32.
- **Rueda:** imán pegado con epoxi al disco o al buje, y sensor hall en un soporte a 2–5 mm.
- **Suspensión:** potenciómetros paralelos a los amortiguadores, con rótulas en los extremos y fuelle de goma contra el barro.

### Ruido eléctrico

El encendido CDI genera picos que vuelven locas las lecturas. Usa cable apantallado con la malla a masa solo en un extremo, condensadores de 100 nF en las entradas analógicas, una masa común en un solo punto y filtrado por software (mediana y descarte de valores imposibles).

## Firmware del dispositivo

El ESP32 corre tareas separadas con FreeRTOS, escribe siempre primero en la SD y solo después envía. Así no se pierde ningún dato aunque no haya cobertura.

**Lenguaje:** C++ con ESP-IDF o PlatformIO + Arduino. Alternativa interesante para tu perfil: Rust con esp-rs, aunque es más lento de arrancar.

### Tareas

1. **Adquisición rápida (núcleo 1):** IMU a 100 Hz, suspensión a 200 Hz, RPM y rueda por interrupciones.
2. **Adquisición lenta:** temperaturas y batería a 1–2 Hz, GPS a 10 Hz.
3. **Escritura en SD:** agrupa muestras en bloques y escribe un archivo por salida (un archivo binario o CSV comprimido por sesión, con marca de tiempo del GPS).
4. **Eventos:** detecta en el propio dispositivo sobrecalentamiento, batería baja e impactos fuertes, y los marca para enviarlos con prioridad.
5. **Envío:** al llegar a casa, se conecta al WiFi y sube las sesiones pendientes. Con el módulo 4G, publica un resumen cada 1–5 segundos en tiempo real.
6. **Gestión:** sesión nueva al poner el contacto, cierre limpio al quitarlo y actualización de firmware por WiFi (OTA).

### Formato de datos

- Topics MQTT con estructura tipo Unified Namespace: `{vehículo}/{dispositivo}/telemetry` (lotes de ~1 s con todas las señales), `{vehículo}/{dispositivo}/events` y `{vehículo}/{dispositivo}/status`. Detalle en `docs/data-contract.md`.
- Mensajes compactos: JSON para empezar y Protobuf o CBOR cuando el volumen crezca.
- Cada muestra lleva marca de tiempo, identificador de sesión y número de secuencia, para detectar huecos y duplicados en el servidor.

## Backend y dashboard

Es el mismo stack que piden las ofertas industriales que vimos, con React para cubrir también el remoto europeo. Todo se levanta con `docker compose up`.

| Pieza | Tecnología | Qué hace |
| --- | --- | --- |
| Broker | Mosquitto o EMQX | Recibe los mensajes del quad |
| Ingesta | Servicio .NET 10 (MQTTnet) | Valida, deduplica por secuencia y guarda en lotes |
| Base de datos | PostgreSQL + TimescaleDB | Series temporales con compresión y agregados continuos (por segundo, minuto y sesión) |
| API | ASP.NET Core Web API + SignalR | Consulta de sesiones, métricas y mantenimiento; empuja datos en vivo al navegador |
| Subida de sesiones | Endpoint HTTP en la API | Recibe los archivos de la SD cuando el quad llega a casa |
| Dashboard | React + TypeScript + ECharts o uPlot + Leaflet/MapLibre | Mapa de la salida, gráficas sincronizadas, estado de mantenimiento y alertas |
| Despliegue | Docker Compose; opcional en una Raspberry Pi 5 en casa o un VPS | Servidor siempre encendido |
| Calidad | xUnit, Vitest, GitHub Actions | Tests y CI en cada cambio |

### Modelo de datos

- **devices:** el quad (modelo, año, horas iniciales de motor).
- **sessions:** cada salida, con inicio, fin, distancia, horas de motor, temperatura máxima e impactos.
- **telemetry:** tabla hipertabla de TimescaleDB con tiempo, sesión, señal y valor (o una columna por señal).
- **events:** sobrecalentamiento, batería baja, impacto, anomalía; con gravedad y momento.
- **maintenance\_items:** cada tarea (aceite, filtro, bujía, válvulas, refrigerante) con su intervalo y la última vez que se hizo.

### Pantallas del dashboard

1. **Inicio:** estado del quad (batería, próximo mantenimiento, última salida y alertas abiertas).
2. **Salida:** mapa con el recorrido coloreado por velocidad o RPM, y gráficas sincronizadas que se mueven al pasar el cursor por el mapa.
3. **Comparar vueltas:** dos vueltas superpuestas con su diferencia de tiempo.
4. **Mantenimiento:** tareas con barra de progreso hacia el siguiente servicio y botón de "hecho".
5. **En vivo:** valores actuales por SignalR, cuando hay conexión 4G.

## Funciones útiles

Estas tres funciones son lo que convierte el proyecto en algo que usarías aunque no fuera para el portfolio.

### 1. Mantenimiento según el uso real

- Cuenta horas de motor (RPM por encima del ralentí) y las pondera por carga: una hora a alta RPM y temperatura alta cuenta más que una hora de paseo.
- Cada tarea tiene su intervalo, que sacas del manual de servicio de Suzuki (aceite, filtro de aire, bujía, holgura de válvulas, refrigerante).
- El dashboard muestra cuánto falta para cada servicio y avisa al acercarse. En industria esto se llama mantenimiento basado en condición, y es justo la frase que quieres poder explicar en una entrevista.

### 2. Alertas de salud

- **Batería y carga:** con el motor a más de 3.000–4.000 RPM la tensión debería estar por encima de unos 13,5 V. Si se queda en 12,x V, el estator o el regulador están fallando, que es un problema conocido de este modelo.
- **Temperatura:** aviso si el motor o el escape superan un umbral, o suben más rápido de lo normal para esa carga.
- **Impactos:** registra picos de fuerza G por encima de un umbral (aterrizajes fuertes, golpes). Sirve para relacionar impactos con revisiones del chasis, otro punto débil conocido.

### 3. Detección de anomalías (la parte de IA)

- Empieza con reglas y estadística: temperatura esperada según RPM y temperatura ambiente, y aviso cuando la real se sale de la banda.
- Después, un modelo sencillo (Isolation Forest o regresión) entrenado con tus propias salidas, en Python o con ML.NET.
- Ejemplos de lo que puede detectar: filtro de aire sucio (más temperatura de escape para la misma carga), carburación pobre (EGT alta) o refrigeración que empeora.

## Fases y calendario

Son unas 14 semanas a 8–10 horas por semana. Encaja en las semanas 10–23 del plan de 6 meses (de febrero a mayo de 2027), en lugar de la mini planta simulada. Cada fase termina con algo que funciona y se puede enseñar.

| Fase | Semanas | Qué se hace | Entregable |
| --- | --- | --- | --- |
| 0. Banco de pruebas | 1–2 | ESP32, GPS, IMU y SD en la mesa; simulador de RPM con un generador de señal o un segundo ESP32 | Archivo de sesión con datos simulados |
| 1. Primera salida | 3–5 | Caja, alimentación, RPM, temperaturas y batería montados en el quad | Primera salida real grabada en la SD |
| 2. Plataforma | 6–8 | Mosquitto, servicio de ingesta .NET, TimescaleDB, subida por WiFi y API | Sesiones visibles en la base de datos |
| 3. Dashboard | 9–10 | React: inicio, mapa de la salida y gráficas sincronizadas | Demo navegable de una salida |
| 4. Mantenimiento y alertas | 11–12 | Horas de motor, intervalos, alertas de batería, temperatura e impactos | Pantalla de mantenimiento funcionando |
| 5. Sensores extra y anomalías | 13–14 | Acelerador y rueda; primer modelo de anomalías | Vídeo de demo y artículo técnico |
| Opcional | Después | Suspensión, 4G con tiempo real y antirrobo | — |

## Apple Watch Ultra

El reloj no sustituye al ESP32: mide lo que el quad no puede medir, que eres tú. Con él el proyecto pasa de telemetría de máquina a máquina + operario, lo que en industria se llama *connected worker*. Entra como fase 6 (semanas 15–16), cuando lo básico ya funciona.

| Uso | Qué aporta | Cómo se hace | Esfuerzo |
| --- | --- | --- | --- |
| Pulso del piloto | Esfuerzo físico por tramo, cruzado con fuerzas G y terreno | Grabas un entrenamiento en el reloj; el pulso se exporta de Apple Health y el backend lo une a la sesión por marca de tiempo | Bajo, sin app propia al principio |
| GPS de referencia | Ruta de doble frecuencia para comprobar la precisión del NEO-M9N | Exportar la ruta del entrenamiento (GPX) y compararla con la del ESP32 | Bajo |
| Marcador con el botón de acción | Marcar "algo raro aquí" o una vuelta nueva sin mirar el reloj | App de watchOS pequeña en Swift que envía la marca con su hora | Medio |
| Avisos por vibración | Toque en la muñeca si hay sobrecalentamiento o la batería no carga, sin pantallas | El iPhone hace de pasarela Bluetooth con el ESP32 y manda la notificación al reloj | Alto |
| Caídas y accidentes | Aviso de emergencia si vuelcas | Viene en el reloj: solo hay que activarlo, no reprogramarlo | Ninguno |

- **Flujo de datos:** reloj → Apple Health → iPhone → endpoint HTTP de la API → `tabla telemetry, como señal hr_bpm de la sesión`. Si más adelante el iPhone hace de pasarela Bluetooth y 4G, el módulo SIM7600 deja de ser necesario.
- **Requisitos:** un Mac con Xcode para las apps en Swift. Con una cuenta de Apple gratuita puedes instalarlas en tu propio reloj, pero hay que reinstalar cada 7 días; la cuenta de desarrollador de pago cuesta 99 € al año.
- **Limitación:** el sensor óptico de pulso pierde precisión con la vibración del manillar y el puño apretado. Trata el pulso como dato aproximado y descarta los tramos con ruido.
- **En el CV:** añade Swift, HealthKit y watchOS, y la idea de fusionar datos de máquina y de operario.

## Riesgos y seguridad

El mayor riesgo es el ruido eléctrico y el agua, no el software; por eso la fase 0 se hace en la mesa y la fase 1 empieza con pocos sensores.

| Riesgo | Cómo evitarlo |
| --- | --- |
| Ruido del encendido falsea las lecturas o reinicia el ESP32 | Optoacoplador en RPM, cable apantallado, condensadores, convertidor de automoción y un watchdog que reinicie limpio |
| Agua y barro | Caja IP67, prensaestopas, conectores sellados y fuelles; prueba con manguera antes de salir al campo |
| Vibración rompe soldaduras o conectores | Silentblocks en la caja, cables sujetos cada 15–20 cm, conectores con retención |
| Calor del escape | Termopar con cable de fibra de vidrio; caja y cables lejos del colector y del silencioso |
| Descargar la batería | Alimentación solo con contacto puesto; para el antirrobo, modo de bajo consumo |
| Interferir con el funcionamiento del quad | El sistema solo lee: nada empalmado en el encendido ni en la alimentación de combustible |
| Distraerte mientras conduces | Nada de pantallas en el manillar; todo se mira después de la salida |
| Privacidad de rutas | No publiques rutas con el punto de salida de tu casa; en la demo pública, recorta el inicio o usa datos de circuito |

## Cómo presentarlo en el portfolio

Lo que vende el proyecto es la historia completa: un problema real, hardware instalado por ti, datos reales y una plataforma que los convierte en decisiones.

**En GitHub:** un monorepo con `firmware/`, `backend/`, `dashboard/`, `hardware/` (esquema eléctrico, fotos de la instalación y lista de compra) y `docs/`. El README empieza con un GIF del dashboard, el diagrama de arquitectura y un `docker compose up` que arranca todo con datos de ejemplo de una salida real.

**Demo:** un vídeo de 2–3 minutos: la salida grabada con una cámara, el dashboard reproduciendo esa misma salida y una alerta de mantenimiento.

**Artículo técnico:** un post en LinkedIn o en un blog sobre cómo resolviste el ruido del encendido o cómo detectas un fallo de carga. Los problemas resueltos dicen más que la lista de tecnologías.

**En el CV**, en la sección de proyectos:

> **LTZ 400 Telemetry — End-to-end IoT telemetry platform on a real vehicle** · ESP32 (C++) · MQTT · .NET 10 · TimescaleDB · SignalR · React + TypeScript · Docker
>
> - Designed and installed a sensor system on an ATV (RPM, temperatures, GPS, IMU, battery) with local buffering and MQTT upload.
> - Built a .NET ingestion service and TimescaleDB time-series store; React dashboard with synchronized map and charts.
> - Implemented condition-based maintenance and anomaly detection (charging failure, overheating, impacts).

**En la entrevista**, este proyecto te permite hablar con naturalidad de lo que piden las industriales: datos en el borde, protocolos, series temporales, mantenimiento predictivo y fiabilidad en un entorno hostil.

## Fuentes

- [Suzuki LTZ 400 Specifications — It Still Runs](https://itstillruns.com/suzuki-ltz-400-specifications-7416723.html): motor monocilíndrico de cuatro tiempos, refrigeración líquida, cárter seco y carburador Mikuni BSR36.
- [2004 Suzuki LTZ400 — VINCheck](https://vincheck.info/?p=63324): puntos débiles conocidos (fallos de estator o regulador, grietas en el chasis).
- [Suzuki LT-Z400 2003–2008 — manual Clymer (Haynes)](https://haynes.com/en-us/suzuki/lt-z400/2003-2008-clymer): manual de taller para intervalos de mantenimiento y esquema eléctrico.

Los precios de componentes son aproximados y conviene revisarlos al comprar.
