# Papelería POS — Plan

> **Lluvia de ideas.** Las decisiones de abajo son el punto de partida y pueden cambiar mientras se cierra el plan.

> **Foco actual (2026-10-08):** completar el POS para tener en la matriz lo que hoy se tiene con eleventa, con una caja
> principal y una secundaria, más las funciones ya planeadas: servicios y pedidos, WhatsApp y el módulo de impresión
> que reemplaza a Control Print, y **saber exactamente cuánto se gana** ([qué falta](#para-el-piloto-con-dos-cajas)).
> **Primero (2026-10-10): la versión unicaja de la caja nueva,** para desarrollo, y después **el piloto en la caja 2**,
> que vende con la caja nueva y manda cada venta a eleventa ([camino](#la-versión-unicaja-y-el-piloto-en-la-caja-2)).
> **La meta (2026-10-15): alcanzar a eleventa.** Primero lo que eleventa ya hace y lo que pide dejarlo; lo que no tiene,
> después ([paridad con eleventa](paridad-eleventa.md)).
> **La multisucursal queda pospuesta, no
> retirada:** su propuesta y lo investigado están en [notas](notas.md) e [ideas](ideas.md#varias-sucursales-pospuesto).
> **El central se retomó el 2026-11-30 (dueño):** los pasos 1 a 6 (`6a`–`6f` + tope por sucursal), el simulador del central (paso 7, #425), el panel mínimo `P1a`–`P5` (#421, `016755b6`, #430–#433) y los scripts de operación/instalación en Oracle Cloud ARM64 (`P6` / paso 8, #439 `4ef59b99`) ya están en `main` sin subir nada mientras la sucursal no se enlace; falta únicamente el despliegue y medición física en la VM real + NetBird + TLS y encenderlo (paso 9) ([pasos](propuestas/central-subida-y-cuadre.md#pasos-cada-uno-un-pr-chico), [panel](propuestas/central-panel.md)).

## Contexto

- Papelería con servicios: impresiones, copias, engargolado, enmicado, recargas, pago de servicios y trámites (CURP,
  actas…). Las recargas y el pago de servicios quedan fuera del POS por ahora
  ([idea](ideas.md#recargas-y-pago-de-servicios)).
- Hoy: **1 sucursal con 2 cajas**, la principal y una secundaria (se planea una 3.ª). **2.ª sucursal en camino** y una
  3.ª en unos dos años; en el POS, la multisucursal está [pospuesta](#varias-sucursales-pospuesto).
- Unos **60 tickets al día**, con picos de ~120. La temporada de regreso a clases pesa mucho.
- Inventario de ~500 mil MXN a costo, que creció 10 veces en 4 años; margen bruto anual de ~65 %.
- Se usa **eleventa multicaja** (sin el módulo de clientes, sin apartados ni cotizaciones, y sin nada fiscal). De
  eleventa solo se usa el punto de venta (ni pulso ni facturación). Control Print, que iba aparte, se desinstaló el
  2026-11-30 (dueño): los costos y márgenes de las impresiones ya están en el POS.
- **Todo por la red local,** sin USB: una impresora de tickets para las dos cajas, dos Epson WF-6590, una EcoTank L5590,
  el grabador y un router Tenda; todo por cable salvo la caja 2, que va por Wi-Fi. No hay ningún no-break. El internet
  es de Megacable, y casi siempre que se va, también se cae toda la red local; ya pasaba antes del Tenda
  ([red de la matriz](arquitectura.md#la-red-de-la-matriz)).
- Un número de WhatsApp Business por sucursal, en un celular (también para llamadas); el grueso del trabajo se hace
  desde la PC.
- Las cajas principales se apagan de noche; las sucursales probablemente tendrán horarios distintos.
- **Cámaras Dahua con grabador** en la matriz y en la sucursal 2, que hoy se ven con la app DMSS
  ([cámaras](camaras.md)).
- Posibles dispositivos propios: contador de clientes, presencia en la zona del efectivo, vigilancia nocturna
  ([ideas](ideas.md)).
- **Objetivo:** que el dueño no tenga que estar presente en cada sucursal y tenga control preciso de todas.
- **Fuera de alcance por ahora:** facturación y temas fiscales.

## Decisiones vigentes

| Tema | Decisión |
|---|---|
| Lenguaje | C# / .NET 10 en Windows (impresoras, spooler), el servicio y la web; la app Android, en Kotlin (2026-10-10) |
| Interfaz | Componentes Blazor para la caja (ventana de Windows) y el panel del dueño. Todo operable con teclado; diseño para 1366×768. Rediseño aprobado (2026-10-10) ([propuesta](propuesta-interfaz.md)); sus preguntas se contestan antes de cada entrega |
| Servidor de sucursal | Vive en la **caja principal**, como en eleventa, como servicio de Windows (corre sin sesión iniciada y se reinicia solo) |
| Central | **Pospuesto** (2026-10-08) con la multisucursal; **retomado el 2026-11-30** (dueño): los pasos 1 a 5 de la entrega 6.1 (#265, #263 y #276, #269, #292, #293 y #301, #303 y #304), el cuadre completo **6a–6f** y el tope por sucursal (#335, #339, #349, #350, #416), el simulador con central y cierre técnico M10c (**paso 7**, #425), el panel de solo consulta **P1a–P5** (#421, `016755b6`, #430–#433) y los scripts de operación en Oracle Cloud ARM64 **P6 / paso 8** (`instalacion/central/*` + `InstalacionCentralTests.cs`, #439 `4ef59b99`) ya están en `main`, sin subir nada mientras la sucursal no se enlace. Falta el despliegue y medición física en la VM ARM64 + NetBird + TLS y encenderlo en la matriz (**paso 9**): primero `"Central": { "Activo": true }` en `servicio.json` (#324) y luego enlazar con PIN. **El dueño, 2026-12-03:** «sí, arráncalo si ya se puede». **Ajustes y nube elegida el 2026-11-26:** **Oracle Cloud Always Free en modo Pay-As-You-Go (PAYG)** ($0/mes, ARM64 en Querétaro) para la 1.ª fase del modo servidor (sincronización, precios por sucursal, mercancía/traspasos y panel del dueño). **Fuera del alcance del servidor:** videovigilancia. **Fuera de la 1.ª fase del servidor:** bot de Telegram (en evaluación), WhatsApp e IoT ([propuesta](servidor-remoto.md), [prueba](prueba-sucursales-linux.md), [panel](propuestas/central-panel.md)) |
| Base de datos | SQLite en todas partes; en cada lugar el servicio es el único que escribe |
| Núcleo | Sin dependencias de Windows: lo comparten la caja y los servidores; la app Android usa la API del servicio |
| Inventario | Kardex: solo se agregan movimientos y la existencia es la suma. La existencia nunca detiene una venta: si alguien trae el producto a la caja, existe y la base es la que está mal (2026-10-10, [inventario](inventario.md)) |
| IDs, dinero y fechas | UUIDv7, centavos enteros, UTC; folios sin letra en línea, un consecutivo por sucursal (000123); la letra solo al cobrar sin conexión: las cajas secundarias (`B-000123`) y también la principal (`A-000123` / `PrincipalSinConexion`, dueño 2026-12-03 D7, hecho en #358) |
| Ticket | Sin QR por ahora, como el de eleventa (2026-10-16): «primero igualar a eleventa». Para devolver se escribe el folio impreso: el de la caja (000123, o B-000123 si se cobró sin conexión) o, en el piloto, el de eleventa; con el mismo número en los dos, la ventana enseña los dos |
| Contingencia | Cada caja guarda copia del catálogo y una bandeja de salida: si la caja principal se apaga, las demás siguen vendiendo |
| Escaneo | Siempre contra la copia local del catálogo, también en línea (2026-10-10): la red no entra en el escaneo. Los productos nuevos se dan de alta pocos días a la semana, así que la copia casi siempre está al día; el cobro lleva su versión para que los precios coincidan ([propuesta](propuesta-interfaz.md#rendimiento)) |
| Roles | Sin roles (2026-10-10): cada usuario tiene sus **permisos**, cada uno en «puede», «con autorización» o «no». Al instalar se ponen los de defecto y la primera cuenta tiene todos ([propuesta](propuesta-interfaz.md#usuarios-y-permisos)). Casi no se pedirá autorización: o puede o no puede, y quien no puede le pide a quien sí que entre (Ctrl+U). Por ahora, en Administración solo hay «puede» o «no»; más adelante se decide qué acciones sí pueden pedir autorización (2026-10-15) |
| Clientes | El celular solo identifica un **pedido** al recogerlo. **Clientes registrados**: pocos, los de confianza |
| Impresión | Lo que hace Control Print se reescribe como módulo del POS ([detalle](impresion.md)), para las tres impresoras de inyección de la matriz (dos WF-6590 y una L5590) |
| WhatsApp | API oficial en modo coexistencia; nunca librerías no oficiales. Antes de eso, captura manual desde la PC. **No entra en la 1.ª fase del modo servidor** (2026-11-26): sin central, la API recibe los mensajes en un receptor aparte, nunca con un túnel en la caja principal ([WhatsApp](whatsapp.md)) |
| Alertas y autorización remota | Bot de Telegram programado en la caja principal (pausado). **El 2026-11-26 pasa a evaluación y comparativa** ([evaluación](evaluacion-telegram.md)) y, sin importar lo que se decida, **no entra en la 1.ª fase del modo servidor**: la ausencia del dueño se gestiona con **permisos locales** (encargado con suficiente poder de decisión). Los avisos del día (eliminados, descuentos, devoluciones, mermas…) van al «!» de la caja y al bloque «Para revisar hoy» del corte del día, no a Telegram (dueño, 2026-12-03, D6; hecho en #354 y #423) |
| Panel del dueño | Pospuesto con el central ([propuesta](servidor-remoto.md)). Mientras, Telegram sigue en pausa/evaluación |
| Cámaras | La videovigilancia queda **fuera del alcance del servidor** (2026-11-26, [cámaras](camaras.md)). Lo único vigente ya y sin costo es configurar los grabadores por seguridad ([lista](camaras.md#configurar-el-grabador)) |
| App Android | Nativa en Kotlin (2026-10-10), con la misma API del servicio; sin publicar en la tienda. El celular se da de alta **como una caja más** y baja la copia de la caja (2026-11-08, [celular como caja](celular-como-caja.md)) |
| Fiscal | Fuera de alcance (hoy no se factura nada), pero se guardan clave SAT, unidad y desglose de impuestos para poder facturar después |
| Nube | Por ahora: el respaldo cifrado fuera de la tienda (~~Backblaze B2~~ **lo cambió el dueño el 2026-12-03 (D8):** la segunda copia va a Google Drive, que ya tienen; si a mano o automática se investiga en la ola 2. **Todavía no existe:** los respaldos del POS están en el mismo disco que su base, auditoría 2, A12-04), la vigilancia de la caja principal (Healthchecks.io) y, si se usa antes de haber servidor, el receptor aparte de WhatsApp. Para la 1.ª fase del modo servidor se seleccionó **Oracle Cloud Always Free en modo Pay-As-You-Go (PAYG)** (2026-11-26, [propuesta](servidor-remoto.md)). Azure for Students no sirve: es solo para estudiantes y para uso educativo no comercial |
| Código | La fase 0 ya se programa; las demás fases, hasta cerrar su parte del plan |
| Idioma del código | Dominio en español (`Producto`, `Existencia`, `Corte`); lo técnico en inglés |
| Acceso a datos | EF Core con migraciones; SQL directo donde convenga (kardex, reportes) |
| Pruebas | xUnit. Lo que el puente escribe en eleventa corre contra Firebird en el CI (dueño, 2026-12-03, A3-01: «Opción a»; hecho en ola 2J, #353–#409) |
| Datos reales | Nunca entran al repositorio. Viven fuera de él, en `Documents\TPV` de la máquina de desarrollo |
| Reglas por producto | **Pocas** (dueño, 2026-12-01): nada de casillas ni descuentos automáticos que valgan para un producto y no para otro. Lo que hay que conciliar (copias, lo impreso sin PC, servicios) va como números lado a lado en un reporte o una bitácora, y el dueño los lee. Una regla nueva, solo si no hay una opción más simple, y diciendo por qué ([bitácora de copias](propuestas/cuenta-de-copias.md)) |
| Migración | El inventario **se depura** al pasar al POS nuevo: el catálogo y las existencias de eleventa son punto de partida, no se conservan tal cual. Si un producto cambia de nombre, el de eleventa queda como su sinónimo, para que el que se recuerda lo siga encontrando (2026-10-10); con la terminación del puente, cada variante guarda su nombre en eleventa y la búsqueda también lo encuentra por él, con la caja principal en línea ([terminar el puente](#2026-12-04-terminar-el-puente-con-eleventa)). ~~Las existencias de arranque salen del conteo físico.~~ **Sin día D (dueño, 2026-11-28 y 2026-11-30):** eleventa se deja poco a poco y las existencias no se reemplazan de un jalón: se cuentan por partes, con el conteo cíclico ([catálogo único, decisión 5](propuestas/central-catalogo-unico.md#5-las-existencias-no-necesitan-día-d)). Antes, el piloto: la caja 2 vende con el POS nuevo y manda cada venta a eleventa, que sigue siendo el oficial (2026-10-10, [convivencia](migracion-eleventa.md#el-piloto-convivencia-con-eleventa)) |
| Diagnóstico | Se entrega en Excel, una hoja por análisis |
| Precios | Precio al público con IVA incluido; el desglose de impuestos se guarda aparte. Precio por unidad base: el paquete cuesta las piezas que trae, salvo excepción. Por sucursal: pospuesto con la multisucursal (el modelo ya lo permite) |
| Impuestos | IVA 16 %, 0 % o exento; sin IEPS |
| Cantidades | Se vende por metro y a granel: enteros en milésimas de la unidad base |
| Marca | Catálogo propio de marcas: distingue productos parecidos y sirve para buscar |
| Variantes | Texto libre ("Azul") en la fase 0; con atributos (Color, Tamaño) más adelante |
| Costo promedio | Por sucursal |
| Formas de pago | Efectivo, tarjeta (terminal externa) y transferencia (por verificar). Hoy casi todo es efectivo |
| Impresora de tickets | POS-8360, térmica de 80 mm, ESC/POS; el ticket conserva el formato y el logo del de eleventa. En la matriz hay una sola para las dos cajas y no hay cajón ([notas](notas.md#impresoras)) |
| Red de la tienda | Todo por la red local, sin USB (respuesta del dueño). Propuesta, por aprobar, con lo que ya hay (sin compras, 2026-10-09): IP fijas puestas en cada equipo, todo configurado por IP y los equipos de la tienda en el switch, para que la venta y la impresión no dependan del router ni del internet ([red de la matriz](arquitectura.md#la-red-de-la-matriz)) |
| Seguridad en la red | **El dueño (2026-12-03, D2):** «ningún cliente se conecta a la red, si necesita internet se comparte con el celular como módem, PERO los empleados sí se conectan y considero un riesgo grave confiar solo en que nadie mal intencionado se conectará». HTTP sin cifrar no se da por seguro: avanzan TLS o las peticiones firmadas, con la sesión de D1 ([decisiones](#2026-12-03-lo-que-decidió-el-dueño-sobre-la-auditoría-2)) |
| Reportes | Ventas por día, mes y año a la fecha contra el año anterior, y la ganancia real del mes; la meta es saber exactamente cuánto se gana ([detalle](#para-el-piloto-con-dos-cajas)). Pospuestos (2026-10-09) hasta después de la [prueba con una persona real](#prueba-con-una-persona-real) y de que el dueño la apruebe; se adelantaron el 2026-10-22 (por revisar), y la parte 1 de la entrega 9 ya está ([avance](#primero-la-versión-unicaja-entrega-0)). La utilidad y la ganancia solo las ve el dueño (2026-10-09): en los reportes, quien tiene «Ver costos, utilidad y margen» |
| Administración | Inversión de apertura, gastos fijos e insumos del mes por sucursal: la ganancia mensual real y el punto de equilibrio ([detalle](#administración-y-punto-de-equilibrio)) |
| Git | Ramas cortas por tema, fusionadas a `main` |
| Instalación | La hace el administrador de la PC, una vez y en cada actualización; el día a día corre en un usuario común de Windows, sin privilegios de administrador ([detalle](#instalación-y-usuarios-de-windows)) |
| Actualizaciones | **Regla del dueño (2026-12-03):** «antes de prender el central las actualizaciones llevarán una revisión sumamente exhaustiva y todos los riesgos o huecos deben estar resueltos antes de considerar el piloto terminado». Sus dos ejes: «la protección y persistencia de los datos y la supervivencia ante la ausencia física de personal cualificado». Para encender el central basta lo de seguridad, dinero y actualizaciones («al central le basta»); lo demás es para dar el piloto por terminado. Además (D10): el token de GitHub de la caja, de solo lectura, y «Actualización», solo para quien tiene «Configuración de la tienda» (hecho en #323, #355, #356 y cierre técnico #425; falta verificación física en Windows de tienda) |
| El orden: el central, la sucursal 2 y la matriz | **Decidido por el dueño (2026-12-04):** «No a las 6 desiciones de la suc2, actualmente el cajero no pero quien administra si esta acostumbrado a eleventa, primero necesitamos el central para que se acostumbre a este, y entonces si podemos hacer el cambio limpio primero en la suc2 y quiza despues de una larga extencion tambien en la matriz» ([el panel del central](propuestas/central-panel.md)) |

### Cómo han cambiado

| Antes | Ahora | Motivo |
|---|---|---|
| Go + Tauri + Svelte | .NET 10 | Un lenguaje para Windows, Android y web, con acceso nativo a impresoras y spooler |
| WPF (caja) + Blazor (panel) + MAUI (Android): tres interfaces | Una sola interfaz Blazor | Control Print ya no condiciona: se escribe una vez para los tres |
| Roles de dueño, encargado y cajero, con reglas por rol | Permisos por usuario; la primera cuenta, con todos | Decisión del 2026-10-10 ([propuesta](propuesta-interfaz.md#usuarios-y-permisos)) |
| App Android en MAUI con la interfaz Blazor | Kotlin nativo, con la misma API | Decisión del 2026-10-10: la interfaz Blazor se diseña solo para la caja, con la mayor rapidez ([propuesta](propuesta-interfaz.md)) |
| PostgreSQL en cada sucursal | SQLite | Cero administración en un sitio sin técnico; el volumen es bajo |
| Mini PC dedicado como servidor | Caja principal | Decisión del negocio (como eleventa); la contingencia de las cajas cubre que se apague |
| Central en la nube con PostgreSQL, luego en la caja principal de la matriz | Servidor virtual con SQLite (pospuesto con la multisucursal) | Las cajas se apagan de noche, los horarios serán distintos y podría haber vigilancia nocturna |
| Integrar Control Print por API | Reescribirlo como módulo del POS | Fue una prueba de concepto; así hay un solo inicio de sesión, base e instalador |
| Niveles de confianza automáticos por celular | Celular solo para el pedido; clientes registrados a mano | No guardar números de más |
| Central desde que abra la sucursal 2 | Multisucursal pospuesta; foco en una sucursal con 2 cajas | Decisión del dueño (2026-10-08): primero igualar lo que hoy hace eleventa, con las funciones planeadas |
| La pantalla de venta de antes (como eleventa) junto a la del rediseño, a elegir por caja | Solo la del rediseño | Decisión del dueño (2026-10-14): «no volveremos a esa versión» |

## Fases

Sin tiempos: se avanza cuando la fase anterior funciona en la tienda. **Foco:** de la 3 a la 5, la API de WhatsApp
(fase 6) y, desde el 2026-11-30 (dueño), la entrega 6.1 del central, por pasos y sin encenderse todavía; lo demás del
central y la 7 quedan pospuestos.

| Fase | Contenido |
|---|---|
| 0. Base e importación | Modelo de datos probado con datos y productos **ficticios**; al final, importación de prueba desde eleventa y diagnóstico con los datos reales ([detalle](#fase-0)) |
| 1. Caja | Venta, cobro mixto, ticket, turnos y corte ciego, roles y autorizaciones, bitácora, contingencia, Telegram, módulo de impresión |
| 2. Inventario | Compras, recepción ciega, presentaciones, conteos cíclicos, etiquetas, sugerido de compra |
| 3. Precios y clientes | Mayoreo, promociones, kits, clientes registrados, crédito |
| 4. Servicios y pedidos | Primero, servicios con costo real: recetas con los consumibles del servicio (micas, espirales, portadas), depreciación del equipo y luz (engargolado y enmicado). Después pedidos, cola compartida, charolas, recogida por celular, duplicados, apartados, listas escolares, captura manual desde WhatsApp |
| 5. Piloto en la matriz | Primero el piloto en la caja 2: vende con la caja nueva y manda cada venta a eleventa, que sigue siendo el oficial ([piloto](#la-versión-unicaja-y-el-piloto-en-la-caja-2)). Después, dejar eleventa ~~con las dos cajas: depuración del inventario, conteo físico inicial, arranque, eleventa como respaldo~~ **poco a poco, sin día D** (dueño, 2026-11-28): el POS puede pasar a mandar en el catálogo en cualquier momento y la depuración y los conteos van por partes ([catálogo único](propuestas/central-catalogo-unico.md#5-las-existencias-no-necesitan-día-d)). Antes: la red de la tienda arreglada y los reportes (la parte 1 se adelantó el 2026-10-22). Las tres impresoras de inyección van con la entrega 4, después de alcanzar a eleventa (2026-10-15); Control Print se desinstaló el 2026-11-30. Desde el arranque, respaldo cifrado fuera de la tienda (~~Backblaze B2~~ Google Drive, dueño, 2026-12-03, D8; todavía no existe: A12-04) y vigilancia de la caja principal (Healthchecks.io) ([qué falta](#para-el-piloto-con-dos-cajas)) |
| 6. WhatsApp y central | **Pospuesto, salvo el central** (retomado el 2026-11-30; pasos 1 a 5 de la 6.1 en `main`, [arriba](#decisiones-vigentes)): el central en su 1.ª fase (entregas 6.1 a 6.5 en Oracle Cloud Always Free PAYG: sincronización, precios por sucursal, panel del dueño y mercancía/traspasos; [propuesta](servidor-remoto.md#entregas)). La API de WhatsApp, la evaluación de Telegram ([evaluación](evaluacion-telegram.md)) y el IoT quedan fuera de esa 1.ª fase |
| 7. Sucursal 2 | **Pospuesta.** Precios por sucursal, traspasos, compras que se reparten, inversión de apertura y punto de equilibrio ([propuesta](servidor-remoto.md)). Si abre antes, abre con eleventa |
| 8. App Android | Preventa y pedidos desde el celular. Preventa: el ticket se arma en el celular, se elige a qué caja mandarlo y ahí llega en espera, con un efecto para que se note ([propuesta](propuesta-interfaz.md#desde-el-celular)) |
| 9. A la medida | Listas escolares avanzadas, dispositivos propios / IoT (fuera de la 1.ª fase con servidor), [piloto automático](ideas.md#asistente-inteligente-piloto-automático) (pospuesto) y lo que se vaya describiendo |

### Fase 0

1. **Modelo con datos ficticios.** No se importan datos reales de momento: el modelo se construye y se prueba con
   productos, precios y movimientos inventados (un generador de datos de prueba).
   - Solo entra lo que pide la importación: sucursal, departamento, marca, producto y variante, códigos, presentaciones,
     precios (incluido mayoreo), costo, proveedor, kardex e historial de ventas. Ventas, turnos y usuarios esperan a
     la fase 1.
   - El historial de eleventa va en tablas propias de "histórico importado", sin mezclarse con las ventas del POS
     (no tiene folios por caja, turnos ni cortes).
   - Los productos se importan como variantes sueltas; agruparlas ("Lapicero azul" + "Lapicero rojo") se hace después.
     Con la terminación del puente, en la ficha: «Mover a otro producto…» ([abajo](#2026-12-04-terminar-el-puente-con-eleventa)).
2. **Diagnóstico en Excel**, primero sobre los datos ficticios.
3. **Al final, prueba con datos reales:** importación desde una copia de eleventa y el diagnóstico con esos datos.
   - Fechas de eleventa: vienen en hora local; se pasan a UTC con la zona de Ciudad de México (con horario de verano
     antes de octubre de 2022).

Solución: `PapeleriaPos.Nucleo` (sin dependencias de Windows), `PapeleriaPos.Datos` (EF Core + SQLite),
`PapeleriaPos.Herramientas` (generador de ficticios, diagnóstico e importador) y `PapeleriaPos.Pruebas` (xUnit).
Nada de interfaz ni servicio hasta la fase 1.

### Depuración del inventario

El POS nuevo es el salto a un control total, así que no hereda los problemas de eleventa. Antes del piloto se limpia
el catálogo con ayuda del diagnóstico y de la importación ("para revisar"), y el conteo físico completo da las
existencias de arranque. No se trata solo de lo que marcó el diagnóstico: también hay productos que ya no existen y
existencias que no son correctas.

- **Importar, limpiar y volver a importar:** la limpieza se puede hacer sobre la base importada, sin tocar eleventa,
  mientras eleventa sigue en uso. Lo que se decida (dar de baja, juntar, cambiar unidad) se guarda para aplicarlo
  igual en la importación final, justo antes del arranque.
- **Existencias:** las de eleventa solo sirven de referencia para el conteo; las que valen son las contadas.

### Administración y punto de equilibrio

Para saber cuánto se gana de verdad cada mes y decidir la tercera sucursal con números reales, no con intuición:
cuánto costó abrir la segunda y cuándo se pagó sola.

- **Inversión de apertura** por sucursal, una sola vez: mobiliario, equipo (impresoras, computadoras, engargoladoras),
  adecuaciones del local, depósito de renta, trámites e inventario inicial. Con fecha, monto y comprobante.
- **Gastos fijos del mes** por sucursal: renta y sueldos, y cualquier otro fijo, como el internet. La luz y los
  insumos, que el dueño también nombró (2026-10-09), van en sus renglones de abajo. **Cada gasto se captura cuando se
  paga,** para que al cierre del mes se sepa cuánto se ganó de verdad: si se paga con el efectivo de la caja, como
  salida (tecla F8) con su categoría; si se paga por fuera, se captura aparte. Son los mismos gastos que se restan en
  la [ganancia neta de los servicios](servicios.md#tres-niveles-de-costo).
- **De las ventas:** la utilidad bruta de cada mes (venta − costo de lo vendido), que ya sale del POS.
- **Insumos del negocio:** lo que la tienda gasta pero no vende, comprado cuando se necesita: un rollo de papel
  térmico a medio mes, cinta, bolsas, artículos de limpieza, tóner de la impresora de tickets. Se registran con
  fecha, sucursal, concepto, categoría, monto y comprobante, y entran como gasto del mes en la ganancia mensual.
  - Si se pagan con el efectivo de la caja, la salida F8 lleva la categoría «Consumibles» (los insumos, como les dice
    el dueño) y queda registrado solo, sin capturarlo dos veces.
  - Los materiales de los servicios (espirales, micas, papel para copias) no son insumos: están en el inventario y se
    descuentan con la [receta](servicios.md#receta-de-un-servicio). Así no se cuentan dos veces.
- **Equipo y luz:** el equipo (impresoras, engargoladora, enmicadora, guillotina, PC) se deprecia por uso o por mes,
  nunca las dos. No hay fecha de compra; propuesta, por aprobar: depreciarlo desde el arranque, con lo que vale hoy y
  los años que le quedan ([notas](notas.md#luz-y-costo-de-los-servicios)). De la luz, cuenta como gasto el recibo menos
  lo que ya se cargó a cada servicio, una sola vez ([servicios](servicios.md#tres-niveles-de-costo)).

Con eso, un reporte por sucursal:

| Indicador | Cómo se calcula |
|---|---|
| Punto de equilibrio mensual | Venta necesaria para cubrir los gastos: (gastos fijos + insumos + luz y depreciación no cargadas a los servicios + mermas y faltantes + comisión de la tarjeta) ÷ margen bruto |
| Ganancia del mes | Utilidad bruta − mermas y faltantes − gastos fijos − insumos − luz y depreciación no cargadas a los servicios − comisión de la tarjeta |
| Recuperación de la inversión | Mes en que la suma de (ganancia + depreciación) alcanza la inversión de apertura |
| Rendimiento | Ganancia anual ÷ inversión |

- El equipo de la matriz que hoy está en el inventario de eleventa (impresoras, engargoladoras) entra aquí como
  inversión, no como mercancía.
- Si la sucursal 2 abre antes de que el POS llegue a la fase 7, hay que **guardar desde ya la lista de gastos de
  apertura con sus comprobantes** para capturarla después; si no, el cálculo empieza incompleto.

### Prueba con una persona real

Alguien de la tienda (no quien programa) prueba solo lo que ya funciona, sin ayuda, en una PC con Windows y sin tocar
eleventa. Sirve para encontrar lo que estorba al usarlo de verdad, mucho antes del piloto.

**Hito: al cerrar la entrega 2 de la fase 2 (compras completas), antes de empezar la entrega 3.** Es lo más pronto en
que tiene sentido:

- Ahí el día de la tienda ya se hace completo en el POS: abrir turno, vender y cobrar, cancelar y devolver, cortes,
  corregir el catálogo y recibir mercancía con el documento del proveedor.
- Antes no conviene: sin la parte 2 de compras, quien prueba capturaría la nota a mano, justo lo que esa parte
  reemplaza, y sus observaciones serían de algo que va a cambiar.
- Esperar a toda la fase 2 tampoco: lo que más importa probar (la venta y el control) ya está, y los conteos y las
  etiquetas se suman después.

**Avance (2026-10-12):** la primera prueba fue el 2026-10-10 con la pantalla de hoy. Según el dueño fue precaria: la
pantalla era muy mala, y por eso se rediseñó la interfaz; la propuesta lo convenció. Antes del siguiente fin de semana
(17 y 18 de octubre) la pantalla nueva tiene que estar lista para la siguiente prueba
([propuesta](propuesta-interfaz.md)).

La preparación (instalador, guía, simulaciones) se hace al cerrar esa entrega. Desde ahí, cada entrega agrega sus
tareas a la guía y la prueba se puede repetir con la versión nueva (con los conteos de la entrega 3, por ejemplo).

- **Solo la caja principal:** el servicio y la caja en la misma PC; no hace falta una segunda caja ni la red. La caja
  se da de alta sola, sin pedir la dirección ni el PIN del dueño.
- **Un instalador:** un solo archivo (`PapeleriaPos-Prueba.exe`) que deja todo listo: el servicio, la caja, una base
  ficticia con los usuarios de prueba y un acceso en el escritorio; se desinstala sin dejar nada. Se arma en GitHub
  Actions (Windows), porque la PC de desarrollo es Linux. Como en la tienda, lo instala el administrador para todos los
  usuarios de la PC y quien prueba lo usa con una cuenta común de Windows
  ([instalación](#instalación-y-usuarios-de-windows)).
- **Autoconclusiva:** trae su guía dentro de la caja: tareas cortas (entrar con la ficha, vender, cobro mixto, cancelar,
  devolver, cambiar de usuario, el corte del turno y el del día, F3 Productos, alta rápida, recibir una compra…) con lo
  que debe pasar en cada una. Quien prueba marca si salió
  bien y escribe lo que vio; al final queda un archivo con sus respuestas para mandarlo.
- **Una guía por versión (2026-10-14):** la segunda prueba (17 y 18 de octubre) es con la pantalla nueva y su guía
  (la versión 3) empieza por entrar con la ficha y vender; siguen cambiar de usuario, el corte del turno y el del día
  (entrega 6); después, con otro turno del cajero, las páginas de Productos, Inventario y Clientes (entrega 8), y al
  final la Configuración (entrega 7). Las respuestas se
  guardan con la versión de la guía y las de otra no se cargan (su archivo se queda). Al terminar una persona, «Guardar respuestas y
  dejar la guía en blanco» deja su archivo en el escritorio y la guía en blanco para la siguiente.
- **Simula lo que no hay:** sin impresora de tickets, el ticket se ve en pantalla; sin Telegram, los avisos que le
  llegarían al dueño se ven en una lista; sin la WF-6590, hay impresiones de ejemplo para cobrar.
- **Se nota que es prueba:** una franja "Prueba: datos ficticios" en la caja y un botón para empezar de cero con la
  base ficticia.
- **Aparte de eleventa:** su propio puerto y su propia carpeta; no lee ni toca la base de eleventa.

### Instalación y usuarios de Windows

El sistema lo instala el administrador de la PC; después, la gran mayoría de las veces se usa desde una cuenta común
de Windows, sin privilegios de administrador. Nada de lo diario puede pedir administrador.

Aquí "usuario" es la **cuenta de Windows** de la PC, no el usuario del POS: el cajero, el encargado y el dueño entran a
la caja con su ficha y su PIN del POS, todos desde la misma cuenta común de Windows.

**El instalador** (2026-10-31): `PapeleriaPos-Instalador-1.0.<corrida>.exe` hace lo del administrador en una sola pasada,
con preguntas sencillas: qué es la PC («Caja principal», «Otra caja» o «La única caja»), sus impresoras, el lector, Control
Print y eleventa; si la PC ya lo tiene, lo actualiza sin perder nada ([Instalar Papelería POS](instalacion.md)). Usa los mismos
scripts, que se quedan como respaldo y para el CI. Desde el 2026-11-11 también muda la base de la tienda de una PC a otra
([la decisión](#2026-11-11-la-mudanza-de-la-base-dentro-del-instalador)).

- **Lo que hace el administrador** (al instalar y al actualizar):
  - El servicio de la caja principal como servicio de Windows: arranca con la PC, sin que nadie inicie sesión.
  - Las cajas en Archivos de programa, con su acceso para todos los usuarios.
  - Las reglas del firewall para la red local.
  - La carpeta de datos de la caja, con permiso de escritura para los usuarios.
  - En cada PC que imprime, una cola local por impresora (las dos WF-6590 y la L5590), con puerto TCP/IP estándar y
    "Conservar documentos impresos" (cambiarlo pide administrador).
  - Actualizar: `actualizar.ps1` del paquete nuevo, con respaldo y vuelta atrás; lo de cada PC (como el puente con
    eleventa) va en `C:\ProgramData\PapeleriaPos\servicio.json`, que actualizar no toca
    ([cómo](pruebas-en-tienda.md#actualizar-la-caja-2-del-piloto)).
- **Lo que se hace desde la cuenta común de Windows:** vender y todo lo de la caja, dar de alta la caja (pide el PIN
  del dueño, no administrador), trabajar sin conexión, cotizar e imprimir.
- **Dónde se escribe:** la base de la sucursal la escribe solo el servicio. Lo de cada caja (su configuración y la
  copia para trabajar sin conexión) va en `C:\ProgramData\PapeleriaPos\Caja`, que el instalador deja con escritura para
  las cuentas de Windows: sirve igual si la dio de alta el administrador o si la PC tiene otra cuenta común.
- **Las impresoras de inyección:** el agente lee los trabajos del usuario que tiene abierta la caja. Si alguien imprime
  desde otra cuenta de Windows, esa cuenta necesita "Administrar documentos" en la cola (lo da el administrador).
- **La prueba con una persona real** se instala igual: el administrador la instala para todas las cuentas de Windows
  y quien prueba la usa con una cuenta común.
- **Desde cero** (2026-10-31): el instalador pregunta el papel de la PC («Caja principal», «Otra caja» o «La única caja») y lo
  deja en `servicio.json` (`"Instalacion": { "UnaSolaCaja": true }` para la única). Al abrir, la caja prueba sola la dirección que
  dejó el instalador: con el servicio en esa PC lo espera un rato; «Otra caja» instalada sin la IP de la caja principal la busca
  en la red. En una base nueva (sin sucursal ni usuarios), la caja de la PC del servicio crea la tienda, la cuenta del
  dueño y esa caja («Tienda nueva», [propuesta](propuesta-interfaz.md#primera-instalación)); el PIN no pasa por el instalador ni por
  la red. Después, «Terminar la instalación» dice lo que falta. Una caja que ya estaba dada de alta nunca crea la tienda: si su caja
  principal amanece con la base vacía (`pos.db` movida o cambiada), se detiene y lo dice. Con «La única caja», el servicio no contesta
  a quien lo busca en la red y no da de alta otras PC (lo dice, con cómo cambiarlo: el instalador otra vez, con «Caja principal»); los
  celulares siguen. **Si la caja principal ya tiene cajas en otras PC, no se elige «La única caja»:** siguen vendiendo, pero si le cambia
  la IP ya no la encuentran solas (no hay búsqueda en la red); el servicio lo avisa en su registro al arrancar.

### La versión unicaja y el piloto en la caja 2

**Decisiones del dueño (2026-10-10):**

- **La versión unicaja es para desarrollo.** La [caja nueva](propuesta-interfaz.md) corre sola en una PC, con su
  servicio y una base de prueba, para ver cómo avanza y cómo se comporta. No es para vender con productos ni clientes
  reales: no le hacen falta respaldos ni importación, y lo que se capture no importa. Va aparte de eleventa, con su
  propio puerto y su propia carpeta, como la [prueba con una persona real](#prueba-con-una-persona-real).
- **El piloto es en la caja 2,** la secundaria de la matriz. Durante un tiempo vende con el sistema nuevo y guarda en su
  propia base, pero manda cada venta a la caja principal igual que hoy lo hace eleventa multicaja: la venta queda en los
  dos lados. Eleventa sigue siendo el sistema oficial en la caja principal
  ([convivencia](migracion-eleventa.md#el-piloto-convivencia-con-eleventa)).

**La meta (dueño, 2026-10-15): alcanzar a eleventa.** Primero lo que eleventa ya hace (vender, cobrar, los cortes, el
inventario y los reportes que usa el dueño) y lo que pide dejarlo (el piloto, el puente y el rendimiento). Lo que
eleventa no tiene va después: las etiquetas de cajones y ganchos, WhatsApp, el ticket desde el celular, los exhibidos y
la temporada, y el módulo de impresión. Qué hace eleventa que el POS todavía no, y en qué orden cerrarlo:
[paridad con eleventa](paridad-eleventa.md) (2026-10-16).

#### Primero: la versión unicaja (entrega 0)

Una primera versión que ya venda, hecha sobre lo que ya funciona: el mismo servicio, el mismo cobro, el mismo ticket y
la misma base. Cambia la pantalla de venta; lo que todavía no se rediseña abre lo de hoy, con sus mismas teclas. Desde
la segunda prueba con una persona real (17 y 18 de octubre de 2026) todas las cajas entran a la pantalla nueva. La de
antes ya no existe: el dueño la quitó el 2026-10-14 («no volveremos a esa versión»); el menú del usuario tiene «Cambiar
de usuario» y «Salir», y una PC que había vuelto a ella la olvida al entrar a la venta. Se instala con
el instalador de prueba que ya existe, y cada entrega que sigue se ve en esa misma versión. Al actualizar, la base de
trabajo de la prueba se queda: en la PC de la primera prueba, «Empezar de cero» (en la franja) antes de la segunda, o
los rápidos seguirán con los precios que inventó la papelería ficticia ($2.30 y $27.00), no con los de abajo.

| Qué | Cómo, por ahora |
|---|---|
| El cuadro de captura | El lector en una sola llamada y en orden; las teclas esperan a que termine el último escaneo (lo anotado en el #56). El código, `12*código`, y el folio, que abre la devolución de hoy |
| Buscar por nombre | Los resultados debajo del cuadro: pedazos de palabra en cualquier orden, el nombre de eleventa como sinónimo, primero lo elegido antes con ese texto y luego lo más vendido; hasta 30, con ↓ |
| La lista del ticket | La cantidad con + y −, Supr para quitar y la línea que se ilumina al agregarse. Sin sonidos por ahora |
| Los rápidos | Copia B/N ($2) y CURP ($10, que vende 10 impresiones mientras Control Print siga aparte), con Alt+1 y Alt+2 y la cantidad antes |
| El panel del total | El total, F12 al «Pagó con» con el exacto en gris, el cambio y cobrar. Sin billetes: se escribe lo que dio. Tarjeta, transferencia y crédito abren el cobro de hoy |
| Tickets en espera | F6 y F5 con sus fichas, guardados en la caja |
| Lo demás | Descuento, precio, artículo común, mayoreo, cliente, verificador, impresiones, entradas y salidas, corte, productos e inventario: lo de hoy |
| Para aprender | Guarda lo que se busca: el texto, cuántos resultados hubo y qué se eligió |

No trae, a propósito: los colores y detalles finales, los permisos por usuario (siguen los roles de hoy), el cliente
como flecha, el cobro mixto dentro del panel, las familias de colores, las fichas para afinar, la bandeja de
impresiones, ni el mostrador y la temporada. Llegan con las entregas que siguen.

**Avance (2026-10-10):** la primera parte ya está:
- la pantalla nueva junto a la de hoy («Probar la pantalla nueva»; la de hoy se quitó el 2026-10-14);
- el cuadro de captura leído en JavaScript, con las teclas que esperan al último escaneo;
- los rápidos, configurables por sucursal (la base de prueba trae Copia B/N y CURP);
- el panel del total con F12 y el cobro en efectivo;
- los tickets en espera con sus fichas, F6 y F5.

La segunda parte, la búsqueda debajo del cuadro, también:
- pedazos de palabra en cualquier orden, con lo escrito resaltado;
- primero lo que esa caja eligió antes con el mismo texto, luego lo más vendido en 90 días;
- ↑ ↓ y Enter, o clic, y `3*texto` para la cantidad;
- Enter sin elegir agrega el primero;
- cada búsqueda se guarda (tabla `Busquedas`), también las que no encontraron nada.

Y la tercera, los tickets en espera que sobreviven a un reinicio o a un apagón:
- se guardan en `caja-local.db` cada vez que cambia el ticket que se atiende (F6, F5, retomar, cobrar);
- también el que se atiende, como estaba en ese momento, y otra vez al cambiar de usuario y al cerrar el turno con el
  corte (2026-10-14);
- son de la caja, no del turno, como en el prototipo: el corte no los borra y vuelven en el siguiente turno, sea de quien
  sea (el corte lo dice);
- al entrar a la venta vuelven a esperar, armados con los precios de cuando se agregó cada producto;
- «Empezar de cero» los borra.

Con eso, la entrega 0 queda completa. El nombre de eleventa como sinónimo llega cuando la limpieza del catálogo cambie
nombres; mientras tanto, los nombres son los mismos de eleventa.

**Avance (2026-10-11), entregas 2 y 3, primera parte:** lo que se ve en la pantalla de venta ya es como el
[prototipo](propuesta-interfaz/prototipo.html):
- **La base visual:** sus colores, letras, medidas e íconos.
- **Arriba:**
  - la caja, principal o secundaria;
  - los módulos que tiene quien entró;
  - el estado: el servicio aquí o la conexión con la principal, la impresora de tickets y las impresiones por cobrar;
  - el usuario, con su menú (Ctrl+U para cambiar de usuario).
- **Los permisos de la sesión en una sola consulta** (`GET /api/usuarios/{id}/permisos`, también sin conexión, con la
  copia de la caja):
  - lo que no puede no aparece, ni su tecla;
  - lo que pide autorización lleva el candado con el nombre de quien autoriza;
  - lo que tiene límite lo dice («Descuento hasta 10 %»).
  Siguen los roles de hoy: los permisos por usuario son la entrega 1.
- **«/»:** todas las acciones que tiene, con su tecla, y se filtran escribiendo («/desc»).
- **Las acciones del artículo,** pegadas a su fila: precio, descuento, mayoreo y quitar.
- **El panel del total:**
  - el cliente como flecha, con lo que debe y «Abonar»;
  - tarjeta y transferencia junto a «Pagó con»;
  - el ahorro por mayoreo.
- **La barra de teclas** de la propuesta, con el conteo del día a la derecha.

**Avance (2026-10-11), segunda parte: los paneles.** En la pantalla nueva, lo de la venta ya no tapa el ticket: va en el
panel de la derecha y vuelve con Esc.
- **Qué va en el panel:**
  - cliente (Ctrl+L) y abono (Ctrl+B);
  - descuento (Ctrl+D) y precio (Ctrl+E);
  - artículo común (Ins), entrada y salida (F7 y F8);
  - mayoreo (F11) y verificador (F9);
  - impresiones por cobrar (F2), ventas del día, devolución y cotizar;
  - el cobro con tarjeta, transferencia o crédito, el alta rápida, la reimpresión y el ticket en pantalla.
- **Lo que pide autorización la pide ahí mismo,** en el mismo panel.
- **Las listas anchas van como tarjetas,** para que quepan: clientes, impresiones, ventas del día y lo que se devuelve.
- **Los módulos de arriba** (productos, inventario, clientes, corte y configuración) y el conteo siguen encima.
- **F10** solo pone el cursor en el cuadro, donde salen los resultados.
- **«Tarjeta» y «Transf.»** abren el cobro con esa forma y el total en ella.
- **Al cobrar, el cambio en grande** se queda en el panel hasta que se escanea al siguiente cliente. Si el ticket no
  salió, ahí mismo están «Reintentar», «No imprimirlo» y «Verlo en pantalla».
- **F12 mueve el cursor a «Pagó con» en el navegador mismo,** sin esperar al servicio: lo que se teclea enseguida ya no
  cae en el cuadro de captura.
- **Con un panel abierto, las teclas siguen** (2026-10-14, antes solo Esc): la del mismo panel lo cierra (F9 o Esc
  regresan a vender); los botones de la barra, igual. Supr, las flechas, + y − son del panel.
  - Los que se dejan sin perder nada (verificador, mayoreo, cliente, ventas del día, el ticket en pantalla, cotizar y
    transferencias) se dejan con cualquier tecla: la de otro panel cambia a ese, F12 va al cobro y las demás hacen lo de
    siempre.
  - Los que tienen campos (artículo común, descuento, precio, entrada y salida, abono, devolución, alta rápida,
    impresiones por cobrar) esperan su Enter o Esc, y con otra tecla lo dicen en el panel: lo escrito no se pierde ni
    se cobra sin ello. Igual la autorización de un cobro (fiar arriba del límite, debajo del costo).
  - Lo que va encima, solo con Esc.

**Avance (2026-10-11), tercera parte: el cobro mixto y «Más».** En la pantalla nueva todo el cobro va en el panel del
total, también con cliente registrado; la ventana de cobro quedaba solo en la pantalla de hoy, y se quitó con ella
(2026-10-14).
- **«Tarjeta», «Transf.» y «Crédito»** (o «A favor», con saldo a favor) agregan cada uno su renglón con lo que falta:
  - el monto se cambia si es solo una parte, y «Pagó con» cubre el resto en efectivo, exacto (hasta el 2026-12-05, al
    peso);
  - tarjeta y transferencia llevan su referencia, y la transferencia queda por verificar;
  - el crédito dice lo que debe y lo que le queda. Si pasa el límite, el panel lo avisa con quién lo autoriza, y al
    cobrar se autoriza ahí mismo;
  - si las otras formas cubren todo, F12 lleva el cursor a «Cobrar» y otro F12 (o Enter) cobra.
- **Si al cobrar algo queda debajo del costo,** después de autorizarlo se sigue con el cobro, sin volver a pedirlo.
- **Los tickets en espera:** 3 fichas a la vista y los demás en «Más (N)», con la hora, los artículos y el total. Con
  más de 5, el menú lleva flechas que lo deslizan al pasar el mouse; se cierra con Esc, con un clic fuera o al elegir uno.
  (2026-11-22: con nombre al poner en espera y el menú de F5; ver «2026-11-22: tickets en espera con nombre».)

**Avance (2026-10-11), cuarta parte: quién autoriza, por su nombre.** En la pantalla nueva la autorización ya no pide
escribir el usuario de quien autoriza:
- **arriba dice quién lo autoriza** («Lo autoriza Encargado de prueba o Dueño de prueba») y, debajo, qué se autoriza;
- **si son varios, una ficha por cada uno** (primero el encargado, al final el dueño). Se toca la de quien está ahí y
  el cursor pasa a «PIN de …»; si es uno solo, el cursor ya está en su PIN;
- **vale igual en el panel y en lo que se abre encima** (inventario, clientes…), con Telegram como antes;
- **los permisos de la sesión traen el usuario** de cada quien autoriza, no solo su nombre
  (`PermisoDeSesion.Autorizan`, también sin conexión). El servicio sigue revisando el PIN y el monto.
- La pantalla de hoy, donde se escribía el usuario, se quitó el 2026-10-14. Escribir el usuario de quien autoriza solo
  queda cuando no se tienen los permisos de quien entró: sin conexión y sin la copia, o en «Productos e inventario, sin
  cortar», que no los pide.

**Avance (2026-10-11), quinta parte: las familias en la búsqueda.** Lo que solo cambia en una cosa va en un renglón, con
el nombre sin eso y los valores como fichas. Un análisis de los nombres del catálogo, con la copia local, mostró qué
cambia más entre productos casi iguales: la medida, el color y la marca, y menos el contenido y, en cuadernos, el rayado
(los números se comentaron en el chat).
- **Qué se despliega:** lo primero que cambia entre los resultados, en este orden: color, tamaño, marca, contenido (en
  cuadernos, el rayado primero). Con «lapicero negro» el color ya no cambia y se despliega el tamaño. **Tab** (o un clic
  arriba de la lista) despliega por otra cosa, y la caja lo recuerda para ese texto.
- **El renglón:** el nombre de eleventa sin lo que cambia, las fichas (el color con un punto de referencia, no el tono
  exacto) y el precio, «desde» si cambia según el valor (el costo de compra es distinto, decisión del dueño). Un clic en
  una ficha la agrega.
- **Enter agrega lo que se escribió** (decisión del dueño, 2026-11-07, al probar la caja 2 con la base real: «la lista sí
  trae lo que escribí, pero el renglón junta varios y Enter agrega el más vendido, no el que escribí»; antes, el
  2026-10-11, era siempre el más vendido). En cada familia, en este orden: el del código escrito; el que tiene su valor
  dicho completo en lo escrito (cada palabra de su color, medida, marca, contenido o rayado es un pedazo escrito; los
  números se comparan como números y uno sin unidad vale por la medida: «liston 1» es el «Liston 1.0», no el 1.5 ni el
  12.0, y «0.7» es el de 0.7 mm), y entre varios el que usa más pedazos («azul rey» es Azul rey; «azul», Azul); lo
  escrito que dice el nombre de la familia no cuenta (con «rosa c/oso», «rosa» es el producto, no el color); si lo
  escrito no dice cuál, lo que esa caja eligió antes con ese texto, y si no, el más vendido. Ese va marcado entre las
  fichas, el renglón sale con su nombre y dice por qué («Enter agrega Azul, lo que escribiste», «… el que elegiste
  antes» o «… el más vendido»); Enter sin abrir la lista hace lo mismo. La cantidad va antes del asterisco, también
  en lo que se vende por metro: «0.8*liston 1» son 0.8 m del 1.0. El orden de los renglones no cambia. **→** (con el
  cursor al final del texto) o la flecha del renglón la despliegan: cada valor con su código, precio y existencia, el
  cursor en lo que agrega Enter y la etiqueta «más vendido» en el más vendido; **↑ ↓** y Enter eligen otro; **←** o
  **Esc** la cierran. El Enter del lector nunca se aplica a la lista.
- **Cómo se lee el nombre** (`LectorDeNombres`, en el núcleo; igual en línea y sin conexión):
  - la primera palabra es el producto; los colores, con su tono («Azul Rey»), sin género ni plural;
  - el surtido («V/Colores», «Colores Surt.») es un color más, al final, con un punto de varios colores;
  - las medidas se comparan igual aunque se escriban distinto («1.0 Mm», «1mm», «1.0»), y lo que acompaña a los
    milímetros («P/Fino», «P/Mediano») va con la medida;
  - la marca es lo último del nombre que no es color, medida ni contenido; se aprende de lo que se repite al final de
    nombres de varios productos, y valen las dadas de alta;
  - los juegos y paquetes no se juntan con la pieza; el tipo (gel, push, borrable) va en otro renglón, porque casi
    siempre cambia el precio.
- **Vocabulario confirmado con el dueño:** en los nombres de eleventa, «P/» es «para»; Kilométrico, Magistral, Tatoo,
  Colorella y Diurex se tratan como marca. Los surtidos siguen como un solo producto.
- **La búsqueda** manda con cada resultado cuántas veces se vendió en 90 días y el nombre en pedazos; la pantalla nueva
  pide hasta 200 productos para que las familias salgan completas y muestra 30 renglones.

**Avance (2026-10-11), sexta parte: afinar y el error de dedo.**
- **Afinar con fichas:** con un texto general, arriba de la lista salen las palabras que separan los resultados, de
  la que más separa a la que menos («folder» → carta, oficio, la marca). Un clic la agrega a lo escrito; también se
  puede escribir su principio. Lo que ya sale como ficha en los renglones no se repite.
- **El error de dedo** (`ErrorDeDedo`, igual en línea y sin conexión): si nada coincide exacto, cada pedazo de 4 letras o
  más puede diferir en una letra (cambiada, de más, de menos o dos volteadas). La lista lo dice: «Parecidos a «sobre
  manial»: nada coincide exacto». Primero los que coinciden exacto en más palabras.
- **Se busca también por lo que lee la caja del nombre:** «negro» encuentra «Negra», «plata» el «Plateado», «surtido»
  los «V/Colores» y «1mm» el «1.0 Mm». Así una ficha de medida afina aunque la medida esté escrita distinto.
- **Esc y escribir enseguida** ya no pierde las primeras letras: el cuadro se vaciaba otra vez desde el servicio.

**Avance (2026-10-11), séptima parte: los sinónimos de la tienda.**
- **Configuración › Sinónimos** (desde la entrega 7, Configuración → Venta y cobro → «Sinónimos de la búsqueda»): quien edita el catálogo (el dueño y el encargado) los da de alta uno por uno: «al
  escribir *boligrafo*, también busca *pluma*», con «y al revés» marcado de entrada; una sola palabra de cada lado, sin
  acentos. Quitarlos los desactiva. Queda en la bitácora. Ninguno viene puesto, y lo que se buscó y no se encontró no los
  arma (decisión del dueño).
- **Viajan con el catálogo:** suben la versión, así que el servicio y la copia sin conexión de cada caja los tienen al
  momento (`Sinonimo`, `SinonimosDeBusqueda`, `PaqueteContingenciaDto.Sinonimos`).
- **En la búsqueda:** cada palabra escrita vale por sí misma o por sus sinónimos; desde 4 letras también vale el
  principio («bolig»). Lo que salió por un sinónimo va después de lo que se llama así y lo dice: «por «boligrafo»».

Falta, en este orden:
1. ~~cuántas fichas de espera se ven, en Configuración~~ (hecho con la entrega 7, 2026-10-15);
2. que un surtido se pueda vender por color, como opción del producto (decisión del dueño, 2026-10-11);
3. el nombre de eleventa como sinónimo de cada producto, cuando la depuración cambie nombres.

**Avance (2026-10-14): la pantalla de antes se quitó.** El dueño: «quita la opción de ver la vista actual, no volveremos
a esa versión». Todas las cajas entran a la venta del rediseño, sin «Volver a la pantalla de hoy»; con ella se fueron
la ventana de cobro y la barra de eleventa. El menú del usuario tiene «Cambiar de usuario» (Ctrl+U) y «Salir», que llevan
a la entrada. Ctrl+U cambia de usuario también con una ventana o un panel abiertos, y F1 regresa a vender desde lo que va
encima del ticket. «Productos e inventario, sin cortar» lleva arriba la barra de la venta (Productos F3, Inventario F4,
Clientes y el menú del usuario). Un código que no existe ofrece, según los permisos, «Darlo de alta aquí» y «Venderlo
como artículo común». «Darlo de alta aquí» se quita con la terminación del puente (el dueño, 2026-12-04: «esa función no la necesito»;
[abajo](#2026-12-04-terminar-el-puente-con-eleventa)).

**Avance (2026-10-14), entrega 6: la entrada y el corte,** como en el [prototipo](propuesta-interfaz/prototipo.html):
- **«¿Quién atiende?»:** una ficha por cada usuario activo de la sucursal (y el dueño), con su letra y lo que puede
  hacer. La letra es la inicial; si ya es de otro, la de su apellido o la siguiente de su nombre; se reparten por fecha
  de alta. El PIN es de 4 cifras, con el teclado de la pantalla o el de la PC, y entra solo con la cuarta; si no es, lo
  dice con los intentos que quedan. Esc regresa a las fichas. Sin conexión, las fichas y el PIN salen de la copia de la
  caja. A la izquierda: la caja, la hora, la conexión, la impresora y el turno abierto.
- **Abrir el turno y el turno de otro cajero** van con el mismo acomodo. Quien tiene el corte lo hace ahí mismo, sin
  volver a escribir su PIN; quien no, ve quién lo hace. Ctrl+U y «Volver» llevan a las fichas.
- **El corte del turno** lo hace quien entró y tiene el permiso (hoy el encargado y el dueño): escribe el total del
  efectivo, a ciegas, sin billete por billete ni otra vez el PIN; al cerrar ve lo esperado, lo contado y la diferencia a
  nombre del cajero del turno, y sigue a abrir su turno. Quien no tiene el permiso ve el corte X (sin el efectivo), quién
  lo hace y «Que entre a esta caja». Un escaneo en «Efectivo contado» no se toma como dinero.
- **El corte del día,** para quien tiene «Ver y cerrar el corte del día» (hoy el dueño): todas las cajas y turnos del
  día, lo vendido, el efectivo esperado y contado, las formas de pago, las salidas por motivo, las devoluciones, las
  cancelaciones, lo fiado, los abonos y las impresiones cobradas. Un turno que viene de otro día cuenta solo lo de hoy (lo
  esperado es de todo el turno). «Cerrar el día» espera a que no quede turno abierto ni nada por subir de otra caja; si
  una caja deja de avisar, es solo un aviso. El resumen por Telegram sigue saliendo con cada corte Z que deja la
  sucursal sin turno abierto; «Cerrar el día» no lo manda otra vez si ya salió con alguno de ese día. En el piloto con
  eleventa se ve, pero el día se cierra con el corte de eleventa.
- **API:** `GET api/cajas/{caja}/usuarios` (las fichas, sin usuario, PIN ni hash), `POST api/cajas/{caja}/sesion`,
  `GET api/turnos/{turno}/corte-informativo`, `POST api/turnos/{turno}/corte-z` con el total,
  `GET api/cajas/{caja}/corte-del-dia` y `POST api/cajas/{caja}/corte-del-dia/cierre`.
- **Por ahora, la propuesta** en lo que el dueño no ha contestado: el corte del turno, solo con el permiso; el corte del
  día, solo el dueño (el permiso se le puede dar al encargado en las reglas).
- **Los tickets en espera son de la caja,** como en el prototipo: cambiar de usuario guarda también el que se atendía, y
  el corte no los borra; vuelven en el siguiente turno. Antes el corte decía que se perdían, y no era cierto.
- **«Productos e inventario, sin cortar»** imprime el estado de cuenta de un cliente igual que la venta (en la impresora
  de tickets o en pantalla); antes ahí «Imprimir» no hacía nada.

Falta: ~~la hora para recordar el cierre del día~~ (hecho el 2026-10-17, con la hora de cierre de la tienda); el largo
del PIN y que dar de baja a alguien no mueva las letras de los demás. El fondo sugerido y el nombre de la tienda ya están
(entrega 7, 2026-10-15). El conteo desde el celular sigue con el usuario escrito.

**Avance (2026-10-17): el corte del día como el de eleventa** («Corte del día y de todas las cajas» en la
[paridad](paridad-eleventa.md#efectivo-turnos-y-cortes)), para quien tiene «Ver y cerrar el corte del día»:
- **El de otro día:** ← y → mueven de día, o se elige en la fecha; abre en el de hoy. El de un día que ya pasó solo se ve
  (con lo que pasó ese día y si se cerró) y se imprime; «Cerrar el día» es el de hoy, con sus reglas. El corte de un turno
  va en el día en que se hizo: el día en que se abrió dice «Corte el …», sin su diferencia, que así no se cuenta dos veces.
  Un día del piloto se ve como tal aunque después se deje el piloto: el turno que cerró el corte de eleventa sigue en el
  día que le toca, «En eleventa». Si pasa la medianoche con el de hoy a la vista, la caja lo nota (lo revisa cada minuto)
  y lo deja solo para verlo; y «Cerrar el día» manda el día que se ve: si ya no es hoy, el servicio no cierra nada, ni ese
  día ni el nuevo, y la pantalla dice por qué (revisión del 2026-10-17).
- **Las ventas por departamento,** como en eleventa, las ve quien ve el corte del día: cada departamento con lo que vendió
  ese día, las impresiones y el artículo común aparte; lo devuelto ese día en la tienda se resta de su departamento. En el
  piloto también lo que se devolvió en eleventa de un ticket de la caja 2, aunque el turno de esa venta ya se haya cortado
  (se resta el día en que se devolvió; el efectivo de los turnos no cambia: no salió de esta caja).
- **La utilidad,** solo para quien tiene «Ver costos, utilidad y margen» (a los demás el servicio no les manda ningún
  costo): la utilidad bruta arriba, y en las ventas por departamento la utilidad y el margen de cada uno. Es lo vendido
  menos el costo que guardó cada venta al cobrar (el promedio del inventario; en las impresiones, el de cada trabajo).
  Como en el resumen del día, el artículo común no entra en la utilidad, y los servicios cuentan sin costo hasta que
  tengan receta.
- **«Imprimir»** manda a la impresora de tickets, a 48 columnas, lo mismo que se ve, también el de otro día: el día y si se
  cerró, lo vendido y sus formas de pago, cada turno con lo que se contó, los movimientos, las ventas por departamento y,
  solo con el permiso, la utilidad (también la de cada departamento). Va por donde se imprime el corte del turno (la cola
  de la impresora lo tomará después).
- **El recordatorio:** desde la hora de cierre de Configuración › Tienda, si el día de hoy no se ha cerrado, quien lo cierra
  ve en la venta «Falta cerrar el día», con los demás avisos del panel y con «Ir al corte»: sin ventana, sin sonido y sin un
  paso más en el cobro. Se va al cerrar el día; si después se abre otro turno ese día, vuelve. Sin conexión con la caja
  principal o en el piloto (el día se cierra con el corte de eleventa), no sale.
- **API:** `GET api/cajas/{caja}/corte-del-dia?fecha=AAAA-MM-DD` (sin fecha, hoy; uno que no ha llegado se rechaza),
  `GET api/cajas/{caja}/corte-del-dia/recordatorio` (204 si no toca) y, al cerrar, `fecha` en `SolicitudCierreDia` (el
  día que se ve; una caja de antes no la manda y es hoy). Sin cambios en la base.
- **Decidido mientras el dueño no estaba, por revisar:**
  - las ventas por departamento, para todos los que ven el corte del día, como en eleventa; su utilidad y su margen, solo
    con «Ver costos, utilidad y margen»;
  - lo devuelto ese día se resta de la venta y la utilidad de su departamento, como en eleventa (una cancelación no: el
    ticket cancelado ya no está en lo vendido); «Vendido hoy» sigue sin restarlo, como estaba, y la utilidad del resumen de
    Telegram tampoco lo resta (un día con devoluciones, las dos no coinciden);
  - la hora del recordatorio es la de cierre de Configuración › Tienda, que siempre tiene una (21:00 si no se cambia, la
    misma del aviso de «fuera de horario»); para no tener recordatorio habría que poder dejarla vacía, y no se hizo;
  - en el piloto no hay recordatorio, porque el día se cierra con el corte de eleventa.

**Avance (2026-10-15), entrega 1: los permisos por usuario,** como en la [propuesta](propuesta-interfaz.md#usuarios-y-permisos):
- **Sin roles.** Cada usuario tiene sus permisos, uno por acción: Puede (con su límite, si lo tiene), Con autorización
  (con candado y quién autoriza) o No (no aparece). Los usuarios nuevos empiezan con los «Permisos por defecto»;
  cambiarlos no toca a los que ya existen. La primera cuenta (el dueño más antiguo) tiene todos, y siempre debe quedar
  alguien con «Usuarios y permisos».
- **Al actualizar, cada quien queda con lo que podía hacer:** el dueño, todo; el encargado y el cajero, las reglas de su
  rol (las de su sucursal, si no las generales y si no las iniciales), con sus límites. Una prueba compara las decisiones
  de antes y de ahora acción por acción, y salen iguales. Las reglas y el rol de antes se quedan en la base, sin decidir.
- **Permisos nuevos:** «Ver costos, utilidad y margen» (el costo de las impresiones, el margen, los costos en conteos y
  compras), «Ver reportes de ventas» (para la entrega 9) y «Configuración de la tienda» (el límite de efectivo; con la
  entrega 7, lo demás de la tienda).
- **«Usuarios y permisos»** reemplaza a «Reglas» en Configuración, como en el prototipo: la lista con los de defecto y
  cada usuario con su resumen, nuevo usuario, y en cada uno la tabla por grupos con Puede / Con autorización / No y su
  límite, «Copiar los permisos de…», «Todos», «Los de defecto», cambiar el PIN y darlo de baja. Se guarda solo.
- **Las pantallas deciden con los permisos de quien entró** (ya no con «dueño o encargado»), también sin conexión.

**Avance (2026-10-15), entrega 7: la Configuración nueva,** como en el [prototipo](propuesta-interfaz/prototipo.html):
el buscador arriba, los grupos a la izquierda (cada uno se ve solo con su permiso en «Puede», sin candados), cada ajuste
con su alcance («Toda la tienda») y guardado solo, con «Guardado a las HH:MM», sin botón ni PIN: el servicio revisa el
permiso de quien entró. También se abre sin cortar, desde «Productos e inventario».
- **Tienda:** nombre (sale en la entrada), dirección, teléfono y horario.
- **Venta y cobro:** cuántos tickets en espera se ven (3), los rápidos (hasta 6, con nombre, cantidad y orden), los
  sinónimos de la búsqueda y los días para devolver (7, informativo).
- **Efectivo y corte:** el límite de efectivo, el fondo sugerido (lo propone «Abrir turno») y el aviso del corte que no cuadra.
- **Ticket:** encabezado y pie a 48 columnas con «Así sale», el logotipo y el ticket de prueba.
- **Impresoras e impresiones:** la impresora de inyección (IP, aviso de tinta, lecturas), la calibración y el desglose.
- **Inventario:** el margen mínimo (salió de F4) y lo que cubre el sugerido.
- **Usuarios y permisos, Cajas, Bitácora, Teclas** (la lista) **y Acerca de.** Avisos por Telegram, como estaba, «en pausa».
- No se pusieron los grupos sin nada real detrás (WhatsApp, Seguridad, Respaldos, Esta caja) ni los ajustes que todavía
  no existen; se agregan cuando exista lo que configuran.

**Avance (2026-10-15), entrega 8: las pantallas de atrás con lista y detalle,** como en el
[prototipo](propuesta-interfaz/prototipo.html): Productos (F3), Inventario (F4) y Clientes ya no son ventanas encima de
la venta, son páginas.
- **Páginas, no ventanas:** bajo la barra de arriba (que se queda, con sus chips y el usuario) se ve la venta o una
  página, con su pestaña marcada. La venta no se deja: se oculta con su ticket, los tickets en espera, lo escrito en el
  cobro y el panel que tuviera, y «Venta» (F1) la regresa tal cual. Abajo, «F1 Volver a la venta» y lo que hacen las
  teclas ahí. Esc cierra lo que esté abierto en la página (la ficha, una tarea, el estado de cuenta) y, sin nada abierto,
  regresa a la venta, como en el prototipo. Ctrl+U cambia de usuario desde donde sea. El corte y la Configuración siguen
  encima, como ventanas. Sin cortar van las mismas páginas, con su barra.
- **El lector y el teclado:** en Productos y Clientes, lo que se escribe o se escanea con el cursor fuera de un campo va
  a su búsqueda (en la venta, al cuadro de captura, como siempre); ↑ ↓ eligen de la lista, Enter abre, y al entrar el
  cursor está en la búsqueda. En las tareas del inventario, el escaneo va a su cuadro del código.
- **Productos abre llena** (antes, vacía hasta buscar): los 50 más vendidos en 90 días, lo mismo con que ordena la
  búsqueda de la venta, con «Ver 50 más» y cuántos hay. Filtros: «Por completar», «Poca existencia» (3 o menos: el
  catálogo no tiene un mínimo por producto) y, para quien ve la utilidad, «Margen bajo» (con el mínimo de Configuración ›
  Inventario). A la derecha, el elegido: precio y mayoreo, existencia, costo promedio y margen (cada uno con su permiso),
  sus últimos movimientos del kardex con su folio, «Etiqueta» (a las etiquetas por imprimir de Inventario) y «Editar»,
  que abre la ficha de siempre ahí mismo. «Nuevo producto», el mayoreo por revisar y las decisiones de la depuración
  siguen ahí.
- **Inventario por tareas:** una tarjeta por tarea, solo las de quien entró, con lo pendiente cuando se lee rápido (lo que
  se está recibiendo, las órdenes en camino, las notas por capturar, lo que falta del conteo del día, las etiquetas por
  imprimir), su límite («tú: hasta $200.00») o quién la autoriza. Cada tarjeta abre la pantalla de siempre de esa tarea,
  con «← Inventario»; por dentro no cambiaron. El sugerido no lleva cuenta: calcularlo lee un año de ventas.
- **Clientes:** la búsqueda por nombre o teléfono, «Solo los que deben» y «Por revisar»; a la derecha, sus datos (mayoreo y
  descuento, lo que debe y su vencimiento, su límite y quién lo cambia, cuánto compra y si paga a tiempo) y su cuenta: el
  estado de cuenta, «Límite y plazo», abonar, devolver el saldo a favor, ajustar el saldo y los movimientos. «Editar», ahí
  mismo. Quien no los administra los consulta, como antes.
- **Lo nuevo del servicio, solo para leer:** la lista de Productos, los últimos movimientos de un producto, lo pendiente
  del inventario (solo cuentas) y quién puede hacer algo, por su nombre. Sin cambios en la base.

**Avance (2026-10-15), entrega 5, parte 1: escanear contra la copia, siempre, y el cobro con su versión,** como lo
aprobó el dueño el 2026-10-10 ([propuesta](propuesta-interfaz.md#rendimiento)):
- **La red ya no entra en el escaneo:** cada caja arma una foto de su copia del catálogo (un diccionario con cada código,
  también los de las presentaciones, y la versión de la copia) fuera del hilo de la pantalla, al abrir y cada vez que baja
  una copia, y la cambia de un jalón. Escanear es buscar ahí, también en línea. Abrir la caja ya no espera a leer la copia.
  `12*código`, el folio que abre la devolución, el orden de los escaneos y los rápidos siguen igual. Sin conexión (y
  mientras sube lo que hizo sin ella) se escanea solo contra la copia, que es contra lo que se cobra sin conexión.
- **Lo que no está en la copia** (recién dado de alta en otra caja) entra en su lugar como «Buscando…» y se le pregunta a
  la caja principal en segundo plano, con medio segundo; lo que se escanea después no lo espera. Si llega, toma su lugar;
  si no existe, lo de siempre (darlo de alta o el artículo común, según los permisos); si no contesta a tiempo, la caja
  lo dice y se escanea otra vez. El cobro, las teclas del ticket (también Ctrl+E y Ctrl+D) y los botones de cada fila (y
  «5*») lo esperan: nunca se cobra un «Buscando…». Lo que se hace con un renglón (su precio, su descuento, su mayoreo,
  los botones de su fila) es de ese renglón aunque mientras tanto llegue un «Buscando…»; con una ventana abierta, la
  selección no se mueve. Una palabra sin números que no está en la copia («SOBRE-A») se pregunta primero como código y,
  si no, se busca como nombre, como antes.
- **El cobro lleva la versión de la copia** (y cada línea la de su precio: la pieza y el paquete del mismo producto
  pueden venir de copias distintas). Si el precio o el mayoreo de algo del ticket cambió después, el servicio no cobra y
  contesta con los precios de ahora; la caja pone el ticket al día y dice «Cambió el precio de …: revisa el total y
  cobra otra vez». No se repite solo. Una caja de antes, y el cobro sin conexión, como siempre. En la base, el historial
  de precios guarda con qué versión quedó cada cambio: una escala de mayoreo que se quita solo deja rastro ahí.
- **Un solo escritor para la base de la caja:** todo lo que se escribe en `caja-local.db` pasa por una cola en su propio
  hilo. La venta y la sincronización ya no se esperan entre sí; las lecturas siguen a la par. La copia de la caja
  principal (varios MB) se guarda en pedazos: lo que la venta escribe mientras tanto espera a lo más uno.
- **Se mide:** del Enter a la línea pintada, con el reloj de la página (la mitad, el 95 % y el 99 % de los últimos 500;
  un escaneo que esperó en la cola cuenta todo lo que esperó), en Configuración › Acerca de › Escanear; y el vigía del
  hilo de la pantalla anota en el registro de la caja cuando se traba más de 30 ms en una ráfaga de escaneos, con lo que
  pasaba.
- **Para la parte 2:** ~~buscar al escribir contra la copia~~ (hecho en la parte 3, abajo); bajar solo lo que cambió,
  avisado por SSE (y que la versión no suba con un PIN mal tecleado ni al abrir un turno, que hoy obligan a bajar la copia
  entera); un plazo por operación y los estados de la red; ~~imprimir aparte; pintar menos~~ (en la parte 3); la prueba
  de la ráfaga con la red simulada; y medir en las PC de la tienda. Mientras tanto, «Quedan 3» y «Sin existencia» al
  escanear salen de la copia: pueden tener hasta media hora (las ventas no cambian la versión); con lo que avise el SSE
  se ponen al día.

**Avance (2026-10-16), entrega 5, parte 3: la pantalla,** como lo aprobó el dueño el 2026-10-10
([propuesta](propuesta-interfaz.md#rendimiento)):
- **Buscar al escribir, contra la copia y sin la red:** la búsqueda es una sola para el servicio y para la copia de cada
  caja (`IndiceDeBusqueda`, en el núcleo) y, con los mismos datos, da lo mismo y en el mismo orden: lo elegido antes en
  esa caja, lo más vendido, los sinónimos, el error de dedo y las familias. La copia lleva lo que hace falta para
  ordenar igual (lo más vendido en 90 días, lo que esa caja eligió con cada texto, todos los códigos y las marcas con
  que se leen los nombres). Buscar toma menos de 2 ms con 5,800 productos (antes, 150 ms de espera y una consulta por la
  red): lo que se escribe a mano se busca en cuanto se teclea, y lo que teclea el lector no busca nada. Enter con un
  nombre agrega el primero, también de la copia. Sin copia (la caja recién instalada, el navegador), como antes.
- **La búsqueda con la copia al día** (con la parte 2): lo que cambia en la caja principal llega a la búsqueda de cada
  caja con el aviso y lo que cambió, en segundos, sin bajar la copia completa: cada producto que cambió, con todos sus
  códigos; si cambió alguno, las marcas con que se leen los nombres (salen de los productos); los
  sinónimos que cambiaron; lo más vendido, completo, cuando la caja principal lo calcula otra vez (una vez al día); y lo
  que esa caja eligió en la búsqueda, solo lo nuevo. La caja pide desde las versiones de lo que tiene. Cada foto puesta
  al día trae su búsqueda: si cambió algo de los productos, las marcas o los sinónimos, su índice se arma otra vez; si
  solo cambiaron existencias, lo más vendido o lo elegido, se usa el mismo. La copia puesta al día queda igual que una
  recién bajada, también en esto (lo cuida una prueba), y entre productos que se llaman igual la búsqueda ordena por
  antigüedad (antes, por el orden en que llegaban): ordena igual que la completa y que la caja principal. Al escanear, los
  códigos que solo cambian en mayúsculas («ZZ-01» y «zz-01») se resuelven igual en las dos: el igual tal cual o, si
  ninguno, el producto más antiguo (antes ganaba el primero de la lista, y en la copia puesta al día lo que cambió va al
  final). Lo elegido en la búsqueda mientras se arman los cambios ya no se pierde. Al agregar un sinónimo ya no se baja la
  copia: llega con el aviso. El formato de la copia pasó a 2: una de antes se baja completa una vez.
- **Pintar menos:** cada renglón del ticket es su propio componente: al escanear se pinta el renglón nuevo y el que
  estaba elegido, y la pantalla una sola vez. Con 20 renglones, un escaneo le mandaba a la página 449 cambios y cambiaba
  134 manejadores de eventos; ahora, unos 40 y 5.
- **Imprimir aparte:** todo lo de la impresora de tickets (el ticket, las reimpresiones, los comprobantes, el corte y el
  ticket de prueba) va a una cola de la caja y la pantalla queda libre al momento: cobrar ya no espera a que salga el
  ticket, ni el aviso de retiro. Si la impresora no contesta al conectarse (puede estar imprimiendo lo de la otra caja),
  se vuelve a intentar sola unos 15 s, sin que salga dos veces. Si no sale, la cola se detiene y lo dice con
  «Reintentar» y «No imprimirlo» (en el panel del cobro, arriba del total, en el estado de arriba, en el corte y en la
  entrada); lo que sigue espera en su orden. «No imprimirlo» lo deja sin imprimir, sin preguntar, lo anota en el
  registro de la caja y la cola sigue: es para cuando el cliente ya se fue, o cuando no salió con «no confirmó» y pudo
  salir ya (con «Reintentar» saldría dos veces); el ticket se reimprime desde las ventas del día. Un ticket que ni se
  puede armar para la impresora (el logo dañado) también queda como «no salió», con «Verlo en pantalla». Si se cierra
  la caja con algo sin imprimir, pregunta antes y lo anota en el registro. El pulso del cajón va al principio del
  ticket: si se mandó, el cajón se abre aunque el papel no salga (en la tienda no hay cajón).
- **F12** ya pasaba el cursor a «Pagó con» en la misma tecla, sin esperar a .NET (menos de 1 ms); ahora lo cuida una
  prueba.
- **Abrir la caja:** al publicar para Windows va ya compilada (ReadyToRun). La entrada sale con la copia, sin esperar a
  la red (la caja, su turno y las fichas), y la caja principal la pone al día cuando contesta; el registro del día anota
  a los cuántos segundos salió. Las letras ya eran las de Windows (Segoe UI), ninguna de internet.
- **Falta, en la tienda (un sábado o domingo):** dos tickets a la vez desde las dos cajas a la POS-8360, para ver si
  espera, rechaza o corta (si no conecta, la cola reintenta sola; si corta a medio ticket, dice «no salió» y espera
  «Reintentar» o «No imprimirlo»); y medir allá lo que tarda escribir, escanear y abrir la caja. La parte 2 (la red y la
  copia al día) ya va junto con esta (abajo).

**Avance (2026-10-16), entrega 5, parte 2: la red y la copia al día,** como lo pide la
[propuesta](propuesta-interfaz.md#rendimiento) (puntos 4, 5 y 6):
- **La versión solo sube con lo que lleva la copia:** los productos, presentaciones, códigos, precios y mayoreo, las
  marcas y los sinónimos; los usuarios (nombre, usuario, el hash del PIN, si está activo y su sucursal) y sus permisos; la
  caja, el ticket, la configuración que se usa sin conexión y los clientes. Ya no la suben un PIN mal tecleado, entrar,
  abrir o cerrar un turno, el último costo de un proveedor (cada compra), el margen de un departamento ni lo que la copia
  no lleva de la configuración (los rápidos, las alertas, las etiquetas, el sugerido). Antes cada una de esas hacía que
  las dos cajas bajaran la copia entera. Lo que se quita (un código, una presentación, una escala de mayoreo, un permiso)
  queda anotado con su versión, y la versión sube dentro de la transacción del cambio: dos cambios a la vez ya no pueden
  quedar con la misma.
- **Las existencias con su propia versión:** una venta sube esa y no la del catálogo. «Quedan 3» y «Sin existencia» al
  escanear se ponen al día en segundos (antes, hasta media hora). La existencia sigue sin detener la venta.
- **Solo lo que cambió, avisado por SSE:** la caja principal avisa a cada caja (`api/cajas/{id}/avisos`, un canal de solo
  ida, con la llave de la caja) sus versiones cuando cambian, y un «vivo» cada 15 s. La caja pide lo que cambió desde la
  suya (`api/cajas/{id}/cambios`): los productos que cambiaron, completos; los que ya no van; las existencias que
  cambiaron; y de lo demás, solo lo que cambió. Lo aplica de fondo, arma su foto como siempre y la cambia de un jalón; lo
  del catálogo se guarda al momento en su base, lo de existencias cada 10 minutos (al abrir, pide las que cambiaron). Si
  el aviso se corta, se vuelve a conectar sola; el latido queda de respaldo y también pide lo que cambió.
- **Cuándo baja la copia completa, como antes:** si no tiene copia, si la caja principal se reinició o empezó de cero (otra
  base), si cambió el formato de la copia, si son muchos cambios (una cuarta parte del catálogo), si pedir los cambios
  falla, y por si acaso cada 4 horas. Una caja de antes funciona igual con el servicio nuevo, y una caja nueva con un
  servicio de antes hace lo de siempre (latido y copia completa). Si la caja y la caja principal arman la copia en
  formatos distintos (mientras se actualiza una antes que la otra; la caja principal dice el suyo en el latido y en el
  aviso), la caja no pide cambios y la baja completa solo cuando cambia el catálogo o cada media hora; antes la bajaba
  completa con cada latido y cada aviso.
- **La red con plazos:** dos conexiones aparte, una para lo que espera el cajero y otra para lo de fondo (el aviso, la copia,
  la bandeja). Lo de la venta que también se puede hacer con la copia lleva plazo: leer, 800 ms; cobrar y lo demás que
  escribe, 2.5 s (los 2 s que la caja principal espera el folio de eleventa en el piloto, y medio segundo para la red). El
  plazo es solo de esa operación: lo que se pide después (la cuenta del turno) ya no lo lleva. Lo de atrás (reportes,
  catálogo, inventario) y el corte Z, hasta 15 s, como antes; el corte Z lleva su Id desde la caja: si la respuesta se
  pierde y la caja lo hace con su cuenta, al subir ya está (antes se quedaba con «El turno ya está cerrado»). Keepalive
  de TCP (pregunta tras 5 s sin nada, cada 2 s, 3 veces) y conexiones que se renuevan cada 2 minutos: una conexión medio
  muerta tras reconectarse el Wi-Fi se nota en unos 11 s.
- **El cobro que no llega a tiempo** se hace con la copia y va a la bandeja con el mismo Id. Si la caja principal sí lo había
  guardado (solo se perdió la respuesta), al subir queda una venta, con el mismo folio que se imprimió (la serie de la caja
  sigue igual por los dos caminos), una sola vez en el turno y una sola vez hacia eleventa, y lo de su bitácora (el
  descuento, el precio cambiado) una sola vez. La pantalla enseña un solo ticket. También si las dos llegan a la vez. Si
  con la copia tampoco se puede (algo recién dado de alta que la copia no tiene, impresiones), no se sabe si quedó: el
  panel lo dice, ese folio se aparta (el siguiente cobro sin conexión no lo repite) y el ticket solo se cobra en línea con
  el mismo Id; al volver la red, si ya había quedado, sale el mismo y el panel dice «Ese ticket ya había quedado cobrado».
  Si una caja sube con el Id de una venta que ya está otra distinta, no se descarta callada: queda por revisar.
- **Buena, lenta o caída:** el latido mide lo que tarda la caja principal en contestar. Lenta: dos latidos seguidos de
  300 ms o más, o algo que el cajero esperaba y no llegó a tiempo; caída: no contesta en 2 s. Vuelve a buena con tres
  latidos seguidos de menos de 200 ms (15 s; un Wi-Fi de 150 ms ya no se queda lenta para siempre tras un tropiezo); de una
  caída, en cuanto contesta en menos de 100 ms, salvo que la red vaya y venga (otra caída en menos de 2 minutos): entonces
  pasa por lenta. En lenta la caja trabaja como sin conexión (su copia, su folio, la bandeja), y su copia se sigue poniendo
  al día: si llegó otro precio de algo del ticket, no se cobra con un precio que el cajero no vio (el ticket se pone al día
  y el panel lo dice, como cuando lo dice la caja principal). Lo que no se puede hacer con la copia (devolver, el catálogo)
  se intenta con la caja principal. Se ve donde ya se veía la conexión: «Conectada a la principal · 9 ms», «Red lenta» y
  la franja de arriba.
- **Nada pesado dentro de una petición del servicio:** el catálogo en memoria se recarga de fondo y mientras se contesta con
  el vigente (lo que no tiene, como un producto recién dado de alta, sí espera la recarga), y el cobro se revisa con esa
  misma versión. Las versiones y las llaves de las cajas, en memoria. El cobro lee los productos y su último costo antes de
  tomar el candado de escritura.
- **La prueba de la ráfaga:** 20 códigos (2 ms por carácter, 30 ms entre códigos) con la red lenta (300 ms) y con 30 % de
  pérdidas, mientras sube la versión del catálogo y la otra caja cobra. Quedan las 20 líneas en orden, sin códigos cortados
  y sin ninguna petición a la red de la venta (se cuentan en la red de prueba, no con el reloj).
- **Medido** en la PC de desarrollo, sin red de por medio (el servicio en el mismo proceso), con el catálogo ficticio copiado
  hasta 5,832 productos (el generador da 1,458; la propuesta midió con unos 6,000):

  | | Pesa | Tarda |
  |---|---|---|
  | Copia completa | 4.1 MB | 60–100 ms armarla y mandarla; 90–160 ms leerla; en la caja, ~100 ms armar su foto y 130–300 ms guardarla |
  | Un precio que cambió | 1.1 KB | ~5 ms; en la caja, 150–200 ms esperando que la caja principal recargue su catálogo y 70–130 ms aplicarlo |
  | Una venta (existencias) | 383 bytes | ~2 ms; en la caja, 4–13 ms aplicarla |
  | 40 precios | 29 KB | ~5 ms |

  Por Wi-Fi lo que más pesa es la copia completa (4 a 6 MB), y ahora casi nunca se baja. Se repite con la prueba
  `MedicionCopiaTests` y la variable `MEDIR_COPIA=4` (cuántas veces se copia el catálogo ficticio).
- **Falta:** medir en la tienda, un sábado o domingo: los umbrales de la red lenta con el Wi-Fi de la caja 2, el plazo
  del cobro en el piloto con eleventa, que el aviso vuelva solo tras una caída del Wi-Fi, lo que tarda la copia completa
  por Wi-Fi, y la ráfaga de noche en una PC como la caja 2 con un proxy que agregue retardo y pérdidas. Lo de la pantalla
  (la parte 3: buscar al escribir contra la copia, pintar menos, imprimir aparte y el arranque) ya va junto con esto, con
  lo que usa la búsqueda dentro de lo que cambió (arriba).

**Avance (2026-10-16): los departamentos, en Productos.** Como en eleventa («Departamentos: nuevo, cambiar el nombre,
eliminar»), abajo de la lista de Productos (F3) está «Departamentos», con cuántos productos activos tiene cada uno (el
número los enseña en la lista). Antes solo llegaban de eleventa, y Compras pedía darlos de alta donde no se podía.
- **Alta, nombre, desactivar y reactivar,** con «Productos, precios y etiquetas» de quien entró y en la bitácora. Los
  nombres no se repiten, sin importar mayúsculas, acentos ni espacios de más.
- **Nada se borra:** uno desactivado ya no se ofrece en el filtro, la ficha, el alta rápida ni las compras; el producto
  que se quedó en uno lo sigue diciendo, «(desactivado)». Al desactivar uno con productos activos, pasan antes al que se
  elija; los inactivos se quedan.
- **En el piloto con eleventa** (con su lectura prendida) solo se consultan: se cambian allá, como las altas y los
  precios (2026-10-10), y llegan con la lectura. Un cambio hecho aquí, la siguiente lectura lo regresaría.

**Avance (2026-10-17): cambiar precios de varios a la vez, en Productos.** Como «Actualizar varios» de eleventa, para
cuando un proveedor sube sus precios ([paridad](paridad-eleventa.md#productos-y-precios)). Antes se cambiaban uno por uno
en la ficha. Abajo de la lista de Productos (F3), «Cambiar precios» se abre a la derecha:
- **Cuáles:** los productos activos de un departamento, de una marca, los que coinciden con un texto (como la búsqueda de
  la lista, también con su departamento) o los marcados en la lista. Mientras está abierto, un toque en la lista marca o
  desmarca y, con el cursor en la búsqueda, ↑ ↓ eligen y Enter marca. Hasta 1,000 a la vez.
- **Cómo:** subir o bajar un porcentaje o una cantidad, o un precio fijo, sobre el menudeo; si se quiere, el mayoreo (las
  escalas y los precios por paquete) en la misma proporción; y el redondeo a los 50 centavos o al peso más cercano. El
  redondeo nunca deja un precio al revés de lo pedido (si se sube, no baja) ni en $0, y un precio fijo queda tal cual.
- **Lo que se cobra queda en orden:** el mayoreo nunca queda igual o más caro que el menudeo ni que una escala de menos
  piezas, y un paquete no cuesta más que sus piezas a menudeo; si ya tenía descuento, lo sigue teniendo. Si el redondeo
  lo empareja o lo pasa, ese precio va al paso de abajo (sin ir al revés de lo pedido) o se queda como estaba, y la
  vista lo marca «ajustado»; si ni así cabe, o si sin el mayoreo el menudeo bajaría hasta él, el producto no cambia y la
  vista dice por qué. Además, la caja nunca cobra una escala más cara que el menudeo ni un paquete más caro que sus piezas,
  aunque así hayan quedado capturados.
- **Primero se ve cómo quedan** (Enter): cada producto con su precio de ahora y el nuevo, y lo que no cambia y por qué.
  Quien tiene «Ver costos, utilidad y margen» ve también el margen de cada uno y un aviso si queda debajo del mínimo.
- **«Aplicar» (o Ctrl+Enter) los cambia todos de una vez,** con un solo renglón en la bitácora (cuántos, cuáles, la regla
  y quién) y el historial de cada precio, como en la ficha; las cajas los toman con la versión del catálogo. Si algo
  cambió desde que se vio (otro precio, un producto que entró), no se aplica y la vista se vuelve a pedir; si se pierde
  la respuesta y se oprime otra vez, no se aplica dos veces. Lo hace quien tiene «Productos, precios y etiquetas».
- **En el piloto con eleventa,** el menudeo y las promociones de lo de eleventa se cambian allá, como en la ficha: una
  nota lo dice. Lo dado de alta aquí cambia completo y, de lo de eleventa, su mayoreo de aquí, sin pasar de su menudeo ni
  de sus promociones de eleventa (para subirlo más, primero se sube allá).
- **Por revisar** (decidido mientras el dueño no estaba): el precio fijo, que eleventa tiene; el mayoreo y el redondeo a
  50 centavos ya marcados al abrir; el redondeo que nunca queda al revés de lo pedido; el mayoreo que no cabe más barato,
  al paso de abajo o como estaba (o el producto no cambia); solo productos activos (sin kits), y hasta 1,000 a la vez;
  Ctrl+Enter para aplicar, para que un doble Enter no aplique sin querer.

**Avance (2026-10-22): las promociones con fechas, en Productos.** Lo que en el regreso a clases se hacía con el F11 de
eleventa (dejar al costo los productos estratégicos) y sus 3×2 ([fase 3](fase-3-precios-clientes.md#promociones-y-kits),
[paridad](paridad-eleventa.md#venta-y-cobro)). El dueño las había dejado para antes del próximo regreso a clases; el
2026-10-22 pidió seguir hasta que el POS iguale a eleventa. Abajo de la lista de Productos (F3), «Promociones» se abre a la
derecha, con lo que corre hoy, lo que viene y lo que terminó:
- **Los tipos:** lleva N y paga M (3×2: de cada N iguales, N − M van gratis); el segundo a mitad de precio; un porcentaje
  menos sobre el menudeo, en productos, un departamento o una marca; y el precio especial de cada producto. Cuentan cada
  producto aparte y en piezas, como el mayoreo (un paquete de 12 son 12 para el 3×2); a granel, las unidades enteras. Los
  productos se marcan en la lista de la izquierda, como en «Cambiar precios».
- **Cuándo:** desde un día y hasta otro (o hasta que se termine), los días de la semana que se elijan, en esta sucursal o
  en todas. «Terminar ahora» la quita desde ya; una terminada se puede volver a usar («Volver a usarla»).
- **Se aplican solas y no se acumulan:** el cálculo del precio, el único lugar donde se decide (la pantalla, el cobro sin
  conexión y el servicio lo usan igual), se queda con la que deja el importe más bajo, también contra el mayoreo y el
  mayoreo siempre del cliente: con 5 de algo, el 10 %; con 12, el mayoreo si deja menos. Un descuento con Ctrl+D va encima
  del precio con la promoción; el del cliente registrado, no: se queda lo que más le conviene. Un precio cambiado con Ctrl+E
  ya no lleva promoción.
- **Nunca debajo del costo sin autorización,** como Ctrl+D: al guardarla se revisa su precio más bajo (con el grupo
  completo de un 3×2, y con cada presentación de precio propio) contra el costo con que saldría del inventario; si algo
  queda debajo, la guarda quien tiene «Vender debajo del costo» (antes ve cuáles) o con la autorización de quien lo tiene,
  y la bitácora lo dice. Lo que después quedaría debajo sin autorizarse no la lleva («Fuera por el costo»). «Dejar al
  costo» pone cada producto marcado a su costo (redondeado hacia arriba al centavo), desde hoy y por un mes (se cambia); es
  para quien tiene «Ver costos, utilidad y margen», que también ve el costo y el margen de cada uno.
- **La venta y el ticket la dicen:** el renglón, «Regreso a clases · ahorra $6.00», como el mayoreo; bajo el total,
  «Ahorro por promociones»; el ticket, «Promoción Regreso a clases  -$6.00» bajo el artículo, y cuenta en «Usted ahorró».
  El verificador (F9) da el precio de hoy con la promoción y dice cuál.
- **Las cajas, también sin conexión:** su copia lleva las promociones de su sucursal que no han terminado, también las que
  empiezan después, con sus fechas (el formato de la copia sube a 5). Cada caja decide con su fecha: la que empieza o
  termina a medianoche se aplica sin bajar nada. Los cambios de la copia las traen completas cuando ya no son las suyas
  (por su huella), también si una terminó sin que cambiara nada más; la copia puesta al día queda igual que la completa.
- **El cobro no cobra una promoción que el cajero no vio:** la caja dice qué promoción aplicó en cada línea y con qué día;
  si la caja principal aplicaría otra (empezó, terminó o la cambiaron), contesta como con un precio que cambió, con sus
  promociones, y la caja pone el ticket al día. Lo cobrado sin conexión sube como se cobró, con su promoción.
- **En el piloto con eleventa** no se aplican en la caja 2 ni se dan de alta: los precios se ponen en eleventa
  (2026-10-10), así la caja 2 cobra lo mismo que la caja de eleventa y el puente manda lo cobrado. La página lo dice; solo
  se consultan (y se pueden terminar).
- **Los kits no:** la tienda no los usa en eleventa; siguen pospuestos.
- **Revisión del PR #132** (el mismo día): un precio cambiado con Ctrl+E justo al de la lista ya no da «cambió el
  precio» una y otra vez (es precio cambiado: gasta su autorización, queda en la bitácora y va sin promoción), tampoco
  sin conexión ni en el piloto; el costo se revisa también con la presentación de precio propio (una caja de 12 con un
  3×2); lo que después quedaría debajo del costo se queda fuera hasta autorizarse («Fuera por el costo»); el día de la
  caja solo cuenta cerca de la medianoche y, con la fecha de la PC mal, la caja se pone al día con el de la caja
  principal y lo dice; el descuento del cliente registrado no va encima de la promoción; un descuento en monto más
  grande que el renglón con su nueva promoción primero pone el ticket al día; devolver de una en una las piezas de un
  3×2 suma lo cobrado; el porcentaje con coma («7,5») no se acepta; cuánto falta para el costo solo lo ve quien ve la
  utilidad; Ctrl+E y F11 dicen que el renglón va con su promoción. El navegador de desarrollo sin base local no tiene
  copia y no aplica promociones: es solo para probar.
- **Por revisar** (decidido mientras el dueño no estaba; [la tabla](#decidido-mientras-el-dueño-no-estaba-2026-10-17)):
  que en el piloto no se apliquen; el 3×2 y el segundo a mitad por producto, sin juntar productos distintos de un
  departamento; en un empate gana el mayoreo; el descuento a mano va encima, el del cliente registrado no (se queda lo
  que más le conviene); lo que después quedaría debajo del costo se queda fuera hasta autorizarse, y la autorización
  vale para toda la promoción; el costo se revisa con la sucursal donde se guarda; «Dejar al costo» al centavo y por un
  mes; el nombre de hasta 40 letras; y el día de la caja al cobrar, solo a menos de una hora de la medianoche.

**Avance (2026-10-16): Productos e Inventario en el piloto.** Con la lectura de eleventa prendida, lo que ella pone no
se cambia en la caja 2: si no, la siguiente lectura lo regresaría sin avisar. Una nota lo dice en cada página y el
servicio lo rechaza ([qué se queda fijo](migracion-eleventa.md#la-lectura-de-cada-pocos-minutos-paso-1)).
- **Productos:** de un producto de eleventa, el nombre, el departamento, si se vende, el código de la pieza, el menudeo
  y sus promociones se ven sin cambiarse, y no se depura. Las escalas del F11 o de F3, las presentaciones, la marca y
  lo dado de alta aquí, sí.
- **Inventario:** no se ofrece lo que mueve existencias (recibir compras, los conteos, ajustes, mermas y abrir un
  paquete): el inventario se lleva en eleventa. Las órdenes, el sugerido, las etiquetas y la hoja de códigos, sí.

**Avance (2026-10-17): las ventas de otros días y el historial de cortes,** como «Ventas del día y devoluciones» y el
«Historial de cortes» de eleventa ([paridad](paridad-eleventa.md#la-tabla)).
- **«Ventas del día»** (en «/», el mismo panel; desde el 2026-11-22 es otra, ver [abajo](#2026-11-22-ventas-del-día-como-la-devolución-los-tickets-del-día-por-caja-y-solo-los-tuyos)): abre en las de hoy de esa caja, de todos los cajeros, como antes. Con
  «Ver reportes de ventas» (al migrar, solo el dueño) se cambia de día con ← → o la fecha, y de caja; cualquiera filtra
  por cajero y busca un folio de cualquier día: con su serie («B-000123»), en cualquier caja, como al escribirlo para
  devolver; solo el número, sin ese permiso, en las de esa caja (si no, recorriendo los números se verían las ventas de
  las otras). Cada venta dice su folio (en el piloto, también el de eleventa), la hora, quién cobró, la caja, el total,
  cómo se pagó y si se canceló o se devolvió en parte; reimprimir pide el motivo, como siempre, y «Devolver o cancelar»
  abre la devolución con el folio, con sus reglas.
- **El historial de cortes** va en el corte, junto a «Turno» y «Del día» («/» lo abre ahí): los turnos de cualquier día,
  por caja y cajero, con lo esperado, lo contado, la diferencia, quién lo hizo y cuándo, y «Reimprimir el corte», que
  sale igual que el corte Z al cerrar. Lo ve quien hace el corte de un turno o ve el del día (al migrar, el encargado y
  el dueño); el cajero no: su corte es a ciegas. En el piloto, «Corte en eleventa».
- **Sin conexión,** la caja solo tiene su copia para vender: las ventas y los cortes de todas las cajas están en la caja
  principal, y los dos lo dicen.
- **Lo nuevo del servicio, solo para leer:** `GET api/cajas/{caja}/ventas` (un día, la caja, el cajero o un folio) y
  `GET api/cajas/{caja}/cortes` (un día, la caja y el cajero), con el usuario de la sesión. Sin cambios en la base.

**Avance (2026-10-17): los reportes del inventario, como en eleventa.** Lo que eleventa tiene en F4 y el POS solo tenía
en el diagnóstico en Excel o en la ficha del producto ([paridad](paridad-eleventa.md#inventario)): tres tarjetas nuevas
en Inventario (F4). Solo leen, así que también van en el piloto con eleventa, y salen con su permiso en «Puede»
(consultar no se autoriza).
- **Lo que vale el inventario** (su «Reporte de inventario»): la existencia a costo promedio, el que usa el POS, en
  total y por departamento, con cuántos productos tienen existencia y cuántos están en cero, en negativo o sin costo (lo
  negativo no resta y lo que no tiene costo no suma). A un lado, los productos del departamento que se elige, de lo que
  más vale a lo que menos, o los que están en cero, en negativo o sin costo, de 50 en 50. Solo con «Ver costos, utilidad
  y margen»: los demás no ven la tarjeta, y el servicio lo revisa.
- **Movimientos:** el kardex de toda la tienda en unos días (hoy, ayer, 7 o 30 días, el mes o de una fecha a otra), por
  tipo (ventas, devoluciones, compras, ajustes, mermas, conteos, paquetes, inventario inicial y la lectura de eleventa),
  producto (nombre o código, también escaneado), departamento y quién lo hizo, de 50 en 50 (Re Pág y Av Pág). Cada uno
  con su folio o su motivo, lo que entró o salió, lo que quedó y quién; el costo, solo con «Ver costos, utilidad y
  margen». La ve quien lleva el inventario (el catálogo, los ajustes, las compras, las órdenes, el conteo completo o los
  costos): hoy el dueño y el encargado. Con un año de la papelería ficticia, cada página sale en menos de una décima de
  segundo, también con cinco veces más movimientos.
- **Bajos en inventario:** cada variante puede llevar su mínimo y su máximo en la ficha (F3), como en eleventa, y «Poca
  existencia» usa el suyo (sin él, 3 o menos, como antes). La tarjeta dice cuántos están en su mínimo o debajo; la lista
  va por departamento, de 100 en 100, con cuánto pedir: lo que falta para su máximo, contando lo que ya viene en órdenes
  abiertas, o, sin máximo, lo que pide el sugerido de compra, pero al menos lo que falta para llegar a su mínimo (el
  sugerido no lo conoce). Es un número en la pantalla: los pedidos siguen en las órdenes y el sugerido. La ve quien pide
  la mercancía o pone los mínimos.
- **El mínimo y el máximo** se guardan en la variante, con su migración, y suben la versión del catálogo como cualquier
  cambio de la ficha. Eran del POS: la lectura de eleventa no leía los suyos, así que en el piloto también se ponían aquí
  (desde el 2026-10-24 los trae eleventa, [abajo](#después-el-piloto-en-la-caja-2)). Cada cambio queda en la bitácora, y
  una caja de antes que guarda la ficha no los borra. La venta sigue diciendo «Quedan 2» con 3 o menos: la copia de las
  cajas no lleva el mínimo.
- **Falta:** ~~si la tienda usa los mínimos de eleventa, pasarlos en la importación final (la importación no los lee)~~:
  los usa, y desde el 2026-10-24 los traen la importación y la lectura del piloto. Exportarlos a Excel, como eleventa, ya
  está (2026-10-22, con la entrega 9, parte 2).

**Avance (2026-10-22), entrega 9, parte 1: los reportes de ventas,** como en la [propuesta](propuesta-interfaz.md#reportes) y
el [prototipo](propuesta-interfaz/prototipo.html): los que el dueño usa en eleventa, ventas por día, mes y año a la fecha
contra el año anterior ([paridad](paridad-eleventa.md#reportes)), para saber exactamente cuánto se gana. Se adelantó
(decidido el 2026-10-22, por revisar): lo demás de la paridad ya está y el dueño pidió no detenerse hasta igualar a
eleventa.
- **La pestaña Reportes** (después de «Corte»; también «Reportes de ventas» en «/»), para quien tiene «Ver reportes de
  ventas» en «Puede» (al migrar, solo el dueño; consultar no se autoriza): hoy, la semana, el mes y el año a la fecha,
  siempre contra el mismo periodo del año pasado. ← y → llevan a los anteriores, completos (un día, una semana, un mes
  cerrado o un año). Es una página, como Productos: F1 o Esc regresan a la venta, y al volver se ve el mismo periodo.
- **Arriba,** la venta neta, los tickets y el ticket promedio, con cuánto subieron o bajaron, y la utilidad bruta con su
  margen, solo con «Ver costos, utilidad y margen» (a los demás el servicio no les manda ningún costo). Cuentan como el
  corte del día, con el mismo código: la venta neta es lo cobrado en los tickets que no se cancelaron menos lo devuelto en
  el periodo; la utilidad, lo vendido menos el costo que guardó cada venta al cobrar, con lo devuelto restado y sin el
  artículo común. Una prueba arma un día con devoluciones, una cancelación, el redondeo y un servicio, y el reporte de hoy
  da lo mismo que el corte del día.
- **La gráfica:** las barras de este año (la de ahora, más clara: va a la mitad) y la línea del año pasado, completo; al
  pasar el ratón, el detalle de cada hora, día o mes y el que le toca del año pasado. «Ver como tabla» da lo mismo en
  renglones.
- **Abajo,** por departamento (con el cambio contra el año pasado y, con el permiso, el margen; las impresiones y el
  artículo común aparte), por cajero (lo que cobró menos lo devuelto de sus tickets, y la suma de las diferencias de los
  cortes de sus turnos hechos en el periodo), por forma de pago (lo devuelto, restado de como se regresó, así que suman la
  venta neta) y lo que más se vende (por lo vendido; un producto juntado con otro, en el que quedó).
- **El año pasado sale del historial de eleventa** (sus tickets sin los cancelados, con lo que eleventa les bajó al
  devolver; la utilidad, con el costo que se capturó allá) más las ventas de este POS donde las haya. La importación final
  ya no trae lo que mandó el puente: una prueba arma el piloto, la importación final y el reporte, y la venta del año es
  exactamente lo de eleventa sin los cancelados, sin contar nada dos veces. El historial no trae el cajero ni la forma de
  pago: esas tablas son de lo vendido aquí, y la pantalla lo dice.
- **Con qué se compara** (decidido, por revisar; era una pregunta del plan): hoy y la semana, con 52 semanas antes, el
  mismo día de la semana (un sábado con un sábado); el mes y el año, con las mismas fechas. La semana va de lunes a
  domingo. Lo que incluye hoy se compara hasta el mismo momento del día que le toca (un 29 de febrero, el año pasado va
  hasta el final del 28); un periodo que ya pasó, completo. Los días son los de la tienda, de medianoche a medianoche,
  también con el horario de verano de antes de octubre de 2022.
- **En el piloto con eleventa** la base de la caja 2 solo tiene lo suyo y el historial de toda la tienda de cuando se armó:
  el reporte es de lo de la caja 2, sin el historial y sin comparar, y lo dice («Solo lo que vendió la caja 2: lo de la
  caja principal está en los reportes de eleventa»). Sin conexión con la caja principal, lo dice y espera a que vuelva.
- **Rápido:** se suma en la base (por hora y por producto) y usa los índices de la fecha de las ventas y del historial (sin
  índices nuevos: con una sola sucursal, la base prefería el de la sucursal, que recorre todo, y ya no se le deja). Con dos
  años de la papelería ficticia (unos 20 mil tickets por año: uno como historial y otro como ventas de este POS, con un
  corte por día y alguna devolución), en la PC de desarrollo (la mediana de cinco): hoy 4 ms, la semana 6 ms, el mes
  19 ms y el año 97 ms; por la API, con el JSON, 9, 10, 20 y 93 ms. Todo se lee de un mismo momento de la base, sin el
  candado de escritura: no detiene ningún cobro, y lo que se cobra mientras tanto no deja cifras que no cuadren.
- **Lo nuevo del servicio, solo para leer:** `GET api/cajas/{caja}/reportes/ventas` (el periodo y un día), con el usuario
  de la sesión. En la base, solo una marca en el historial de eleventa: su artículo común (abajo).
- **La revisión del PR #131 (2026-10-22),** corregida con sus pruebas:
  - **El artículo común de eleventa** (código `COMUN-…`, «Productos Comunes», ganancia igual al precio) entraba al historial
    como un producto con costo 0: el año pasado contaba como utilidad al 100 % y no salía en «Artículo común». Ahora la
    importación lo marca (y la migración marca lo ya importado) y el reporte lo cuenta como el de aquí: aparte y sin
    utilidad. Las impresiones que se vendieron en eleventa son productos a granel del catálogo, con el nombre y el
    departamento que les puso la tienda: no se reconocen con seguridad, y aquí se siguen vendiendo igual (los rápidos)
    hasta que el módulo de impresión cobre en la matriz (entrega 4); se quedan en su departamento, que se compara con lo
    mismo. El renglón «Impresiones» es lo que cobra el módulo de impresión (decidido, por revisar).
  - **Una cancelación en eleventa de un ticket de la caja 2 que ya tenía una devolución** (eleventa cancela lo que quedó)
    cancelaba aquí la venta, y el corte del día y los reportes restaban dos veces lo ya devuelto. Ahora es la devolución
    de lo que quedaba: la venta sigue cobrada, todo devuelto, como cuando se devuelve todo en la caja.
  - **Las cancelaciones** del reporte son las que se hicieron en el periodo, como en el corte del día (antes, los tickets
    cobrados en el periodo que se cancelaron); un ticket cancelado sigue sin contar en lo cobrado del periodo en que se
    cobró.
  - **El corte del día** cuenta lo cobrado ese día en la sucursal, por la hora en que se cobró, como los reportes y el
    resumen del día: una venta sin conexión que subía después de que su turno se había cerrado (en otro día) no estaba en
    ningún corte. Su turno sale en la lista, con lo que vendió ese día y sin su corte, que va en el día en que se hizo.
  - **El ticket promedio sin tickets** decía «sin ventas el año pasado a estas alturas»; ahora dice «sin tickets todavía» (o
    «en este periodo»), y una utilidad del año pasado en cero o negativa se dice como es («sin utilidad…», o su cifra).
  - **Febrero:** el 29 del año pasado contaba en la cifra y no en la gráfica de un febrero de 28 días: ahora va en el 28.
  - **Si un periodo no llega** (sin conexión, sin el permiso), ya no se quedan las cifras del anterior bajo el nuevo: se ve
    el error y «Volver a intentar» lo pide otra vez.
  - **El piloto** era solo con el envío a eleventa (`Eleventa:Escribir`); una caja 2 que solo lee el catálogo
    (`Eleventa:Activo`, lo que marca el piloto en la trastienda y en las promociones) también tiene solo lo suyo y el
    historial de toda la tienda: ahora es cualquiera de los dos.
  - **Sin desglose:** si el total de un ticket de eleventa no es la suma de sus artículos (versiones viejas, una línea sin
    cantidad que no se importa), la importación lo avisa y la diferencia sale aparte en las ventas por departamento, así
    suman la venta neta. Lo devuelto en eleventa cuenta el día de la venta (el ticket ya lo trae restado): un mes cerrado
    puede diferir un poco del reporte de eleventa.
- **Falta:** verlo en Windows. Exportar a Excel ya está (la parte 2, abajo).

**Avance (2026-10-22), entrega 9, parte 2: exportar a Excel, guardar archivos desde la caja y «Ventas por período»,** como
en la [propuesta](propuesta-interfaz.md#reportes) («Exportar a Excel»; en el prototipo, «un Excel con una hoja por tabla») y
en la [paridad](paridad-eleventa.md#reportes): lo que quedaba de los reportes de eleventa.
- **Guardar un archivo desde la caja** (hasta hoy no se podía), de una sola forma para toda la caja: en la ventana de
  Windows, «Guardar como» de Windows, encima de la caja, en Documentos (después, en la carpeta del último que se guardó,
  mientras la caja siga abierta) con el nombre que propone la caja principal («Ventas 2026-10.xlsx»); si ya existe, Windows
  pregunta si se reemplaza. Se escribe aparte y se cambia de un jalón: nunca queda un archivo a medias. En la caja del
  navegador, una descarga. Junto al botón se lee dónde quedó, que se canceló o por qué no se pudo (por ejemplo, abierto en
  Excel).
- **El Excel lo arma la caja principal** (con ClosedXML, como el diagnóstico) con los mismos permisos que la pantalla: sin «Ver
  costos, utilidad y margen» no lleva ni la utilidad ni el costo, ni sus columnas vacías. Cada hoja empieza con la tienda, qué
  es y de qué días, quién lo exportó y cuándo, y sus notas (los filtros, el piloto, de dónde sale cada cosa); luego una tabla
  de Excel con filtros, el renglón de los títulos fijo al bajar, el dinero con centavos, las fechas como fechas y un ancho que
  se lee.
- **Qué se exporta:** la pestaña Reportes (el resumen contra el año pasado con las notas de la pantalla, la gráfica como tabla,
  los departamentos, los cajeros, las formas de pago y lo que más se vende, una hoja cada uno); «Ventas por período» (todos
  los tickets con sus totales, hasta 60,000 por archivo, unos dos años; y cada día con sus formas de pago); y del inventario,
  lo que se ve con sus filtros y sin las páginas: los movimientos (el costo, con el permiso; hasta 60,000 por archivo), los
  bajos en inventario y lo que vale el inventario (cada departamento y los productos de la derecha).
- **«Ventas por período»,** como la de eleventa (F3 › Ventas por período: las fechas y la caja; a Excel o a la impresora de
  tickets): un botón en Reportes que la abre ahí mismo, con el acomodo de las tareas del inventario («← Reportes» o Esc
  regresan; F1, a la venta). Hoy, ayer, esta semana, este mes, el mes pasado o de una fecha a otra, y de una caja o de todas;
  los tickets del primero al último, de 100 en 100 (Re Pág y Av Pág), con su folio (en el piloto, el de eleventa), la fecha y
  la hora, la caja, quién cobró, cómo se pagó, el total y si se canceló o se devolvió; abajo, siempre a la vista, los totales
  de todos esos días: los tickets, lo vendido, lo devuelto, la venta neta y las cancelaciones, y cómo se pagó. ← y → llevan a
  los días de antes o de después, del mismo largo (un mes, una semana o tantos días). Cuenta como el corte del día y los
  reportes, día por día: lo vendido es lo cobrado ese día en los tickets que no se cancelaron (el cancelado se lista el día en
  que se cobró), y lo devuelto y las cancelaciones, los que se hicieron ese día, también de tickets de antes. Una prueba arma
  tres días con devoluciones, una cancelación el mismo día y otra al día siguiente, el redondeo, tarjeta y transferencia en
  dos cajas, y cada día da lo del corte del día (el efectivo, sin el redondeo al peso). Con «Ver reportes de ventas».
- **«Imprimir el resumen»** manda a la impresora de tickets, por su cola (como el corte del día, con «Reintentar» si no
  sale), lo de cada día (los tickets y lo vendido; lo devuelto y las formas de pago que no son efectivo, si las hubo), las
  formas de pago del periodo y los totales; no cada ticket (eleventa advierte que eso gasta mucho papel). Sin impresora, se ve
  en la pantalla.
- **El historial de eleventa no se lista** en «Ventas por período»: no trae caja, cajero ni forma de pago. Se dice cuánto hay
  de él en esos días; cuenta en la pestaña Reportes.
- **En el piloto con eleventa,** como en la parte 1: solo lo de la caja 2, sin el historial (es de toda la tienda), y lo dice.
- **Rápido:** con dos años de la papelería ficticia (el último, 20,607 tickets de este POS; septiembre, 1,760), en la PC de
  desarrollo y por la API (la mediana de cinco): «Ventas por período» de un mes da una página con sus totales en 12 ms y su
  Excel completo en 51 ms; el año entero, una página en 36 ms y su Excel en 0.6 s (807 KB). El Excel del reporte del año,
  97 ms; el de los 3,218 movimientos de septiembre (con lo que quedó de cada uno), 125 ms; lo que vale el inventario, 43 ms;
  los bajos, 60 ms. Los totales se suman en la base, por hora y con el índice de la fecha de cobro, y los tickets se leen sin
  traer cada renglón (así, un año tardaba 3.5 s solo en leerse).
- **Lo nuevo del servicio, solo para leer:** `GET api/cajas/{caja}/reportes/ventas/excel`, `.../reportes/ventas-por-periodo`
  (y su `/excel`) y `GET api/sucursales/{sucursal}/inventario/movimientos/excel`, `.../bajos/excel` y `.../valor/excel`, con
  el usuario de la sesión. Sin cambios en la base.
- **Con la revisión del PR #131 (2026-10-22, al juntarla con esta parte):** las cancelaciones de «Ventas por período» (en
  la pantalla, el Excel y el papel) cuentan el día en que se hicieron, como en el corte del día y en los reportes; el Excel
  de los reportes lleva las notas nuevas de la pantalla y el renglón «Sin desglose» (sin costo, como el artículo común); y el
  piloto, también para el Excel y «Ventas por período», es con la lectura o con el envío a eleventa.
- **La revisión del PR #134 (2026-10-23),** corregida con sus pruebas (sin hallazgos altos: las cifras cuadran y el costo no se
  cuela en ningún archivo):
  - **Las fechas:** un año mal escrito en «Del» («26») pedía siglos de días: el Excel armaba un renglón por cada uno (unos 20 s
    y 1.5 GB en la caja principal) y ← tronaba la pantalla. Ahora van del 1 de enero de 2000 a hoy y hasta tres años a la vez
    (los campos lo acomodan solos y la caja principal lo revisa), «Por día» va del primer al último día con algo, ← → no se
    desbordan, y si la caja deja de esperar, la caja principal deja de leer y de armar.
  - **Un Excel que tarda** ya no deja la caja sin conexión: los archivos se esperan hasta dos minutos (lo demás de atrás,
    15 s) y, si aun así tarda, la caja dice que la caja principal sigue armándolo.
  - **Al guardar,** lo que se dice depende del paso que falló: la carpeta (no existe, se quitó la memoria, no deja escribir) o
    el archivo abierto en otro programa, como Excel (antes lo decía al revés). El archivo se cambia fuera del hilo de la
    pantalla.
  - **Las cantidades enteras** se leían «5.» en Excel: ahora «5», y con fracción, «1.5».
  - **Av Pág sostenida** cerca del final regresaba a la primera página: ahora se queda en la última, y una página recordada que
    ya no existe lleva a la última. Lo mismo en los movimientos, los bajos y lo que vale el inventario.
  - **← →** guardan el largo que se eligió: «Esta semana» que empieza un día 1 ya no brinca un mes, unos días cortados en hoy
    regresan a su largo, y «Este mes» el día 1 o «Esta semana» un lunes regresan al mes o a la semana de antes completos.
  - **El Excel de «Ventas por período»** lleva «Cuenta en lo vendido» (el cancelado, en cero), que con una autosuma da lo
    vendido de abajo, y «Devuelto (cualquier día)», que es lo devuelto a cada ticket cuando haya sido.
  - **El Excel de Reportes** es del periodo que se ve: lleva su primer día, no «hoy» (pasada la medianoche, la caja principal
    armaba otro).
  - **De una caja,** la pantalla, el Excel y el papel dicen que lo devuelto y lo cancelado son de sus tickets, se hayan hecho en
    ella o en otra (eso no es el corte del día, que no se separa así).
  - **El resumen impreso** de más de 31 días va por semana y de más de tres meses por mes (un año día por día eran metros de
    papel); un nombre de caja largo se parte en renglones.
  - **Al exportar,** el cursor vuelve al botón (mientras trabajaba estaba apagado y se perdía).
- **Falta:** verlo en Windows: «Guardar como» encima de la ventana de la caja y abrir cada Excel en Excel.

**Avance (2026-10-22): importar y exportar los productos en Excel,** como «Exportar» e «Importar» del catálogo de eleventa
([paridad](paridad-eleventa.md#productos-y-precios)): lo último de «Productos y precios» que eleventa tiene y el POS no.
- **«Productos en Excel»,** abajo de la lista de Productos (F3): se abre a la derecha, como «Cambiar precios». Lo ve quien ve
  Productos; importa quien tiene «Productos, precios y etiquetas» en «Puede», como «Cambiar precios». Esc cierra lo que se ve
  y luego regresa al producto; F1, a la venta.
- **Exportar** la lista como se ve (la búsqueda, que también busca la marca y el departamento; el departamento; «por completar»,
  «poca existencia» o «margen bajo»; con o sin los inactivos), en su orden y sin las páginas, con el encabezado y los títulos de
  los demás Excel (#134). La hoja «Productos» lleva una fila por variante que se vende: su código, los otros códigos, el
  producto y la variante, el departamento, la marca, la unidad, el precio, el mayoreo (desde cuántas y a cuánto; siempre al menos
  dos escalas, para poder agregar una), la existencia, el mínimo, el máximo y si se vende; al final el costo promedio y el
  margen, solo con «Ver costos, utilidad y margen». La hoja «Presentaciones», las cajas y paquetes con sus códigos y su precio
  propio. Los códigos van como texto (Excel no les quita los ceros). Se guarda como los demás Excel, con el nombre «Productos
  2026-10-22.xlsx» (con el departamento, si la lista es de uno). Los kits y los cobros de terceros no van: se cambian en su ficha.
- **Importar** el mismo Excel ya cambiado. En la ventana de Windows se elige con «Abrir» de Windows (`IAbrirArchivo`, junto a
  `IGuardarArchivo`: los dos empiezan en la carpeta del último archivo que se guardó o se abrió, así el que se acaba de exportar
  está a la mano, y se lee aunque Excel lo tenga abierto); en el navegador, con su selector de archivos, como la foto de la
  ficha (#122). Cada renglón se reconoce por su código (uno de su pieza, sin importar mayúsculas, como al escanear); un código
  que no tiene nadie es un producto nuevo; lo que no tiene ningún código (casi siempre un servicio), por su nombre.
- **Siempre primero la vista,** como «Cambiar precios»: qué cambia de cada producto (lo de antes → lo nuevo; el margen, para
  quien lo ve), qué es nuevo (con un aviso si ya hay uno que se llama igual: quizá se le cambió el código), los departamentos y
  las marcas que se dan de alta, y qué se ignora, con su renglón y su porqué. Nada cambia hasta «Aplicar» o Ctrl+Enter.
- **Aplicar,** todo junto en una sola transacción, con un renglón en la bitácora; el historial de cada precio y la versión del
  catálogo los escribe la base, así que las cajas lo reciben con su copia, como un cambio de la ficha. Si algo cambió desde la
  vista no se aplica y se vuelve a ver, con el aviso; si se perdió la respuesta, oprimirlo otra vez no aplica dos veces.
- **Las reglas de la ficha y de «Cambiar precios»:** el mayoreo más barato que el menudeo (y una escala de más piezas, igual o
  más barata que la de menos); una caja, nunca más cara que sus piezas sueltas; lo que cambia, nunca debajo de su costo (a quien
  no ve costos no se le dice cuánto es); un código, de un solo producto. Además, el cobro nunca cobra una escala más cara que el
  menudeo (la red de seguridad de `CalculoPrecio`). Un departamento que no existe se da de alta si quien importa puede (#104);
  uno desactivado no recibe productos activos.
- **Qué se ignora,** cada renglón con su porqué (lo demás del archivo se importa igual): sin código y sin un producto sin
  código que se llame así; un código repetido en el archivo, o que ya es de otro producto o de una presentación; el mismo
  producto dos veces; un código escrito como número al que Excel le quitó los ceros; un número que no se entiende, en cero o
  demasiado grande; una coma que podría ser de decimales («12,50»: se pide 12.50, porque la coma solo separa los miles); lo que
  le falta a uno nuevo (nombre, departamento o precio); el mayoreo igual o más caro que el menudeo o una caja más cara que sus
  piezas; un precio debajo del costo; un departamento desactivado, o uno nuevo con un nombre que no cabe; variantes de un mismo
  producto con distinto nombre, departamento o marca; y lo que no se cambia desde Excel (la unidad, lo que trae una
  presentación, el mínimo de un servicio, un kit).
- **Lo que se tolera:** una fórmula vale lo que calculó Excel; los espacios, el signo de pesos y la coma de los miles
  («$1,234.50»); el dinero se redondea al centavo (lo que se ve con el formato de pesos). Hasta 10,000 renglones por hoja y 8 MB.
- **En el piloto con eleventa** no se importa: las altas y los precios se hacen en eleventa (#106). La pantalla lo dice y el
  servicio lo rechaza; exportar, sí.
- **Rápido:** con 10,000 variantes (la papelería ficticia y productos de relleno), por la API en la PC de desarrollo (con otras
  pruebas corriendo a la vez): exportar, 4.2 s (667 KB); ver qué cambia con todos los precios cambiados, 2.2 s; aplicarlo, 4.9 s.
  Antes de un arreglo, leer 10,000 productos por su Id tardaba casi 40 s (EF arma un parámetro por cada Id): con más de 500, se
  lee todo el catálogo y se filtra.
- **Lo nuevo del servicio:** `GET api/catalogo/lista/excel` (con los filtros de la lista) y `POST api/catalogo/importar/vista` y
  `api/catalogo/importar` (el archivo; al aplicar, con la huella de la vista y su Id). Sin cambios en la base.
- **Decidido, por revisar** (el dueño no estaba; también en «Decidido mientras el dueño no estaba»):
  - un solo botón, «Productos en Excel», abajo de la lista (ya eran siete), con exportar e importar adentro;
  - un renglón nuevo es un producto con una sola variante; la variante nueva de un producto que ya existe se agrega en su ficha;
  - una columna que no viene no cambia nada; una celda vacía quita lo que se puede quitar (la marca, el mínimo, el máximo, una
    escala, un código de «Otros códigos», el precio propio de una caja); el nombre, el departamento y el precio no se vacían;
  - no se importan la existencia ni el costo (cambian con las compras, los conteos y los ajustes, con su kardex), ni la unidad
    (es de la depuración), ni lo que trae una presentación;
  - un renglón con algo mal se ignora completo; si lo que está mal son los precios de una variante, solo los renglones que los
    cambian;
  - un producto «por completar» que cambia en el Excel queda completo, como al guardar su ficha;
  - «Se vende: No» desactiva el producto si tiene una sola variante; si tiene varias, solo esa variante;
  - los departamentos y las marcas que no existen se dan de alta (la vista los dice antes);
  - un precio debajo del costo se ignora (para venderlo así, en su ficha, que lo deja);
  - un código escrito como número que con sus ceros es uno que ya existe se ignora: no se adivina cuál era;
  - hasta 10,000 renglones por hoja y 8 MB por archivo; se exportan hasta 30,000;
  - en el piloto no se importa nada, ni lo dado de alta aquí.
- **Falta:** verlo en Windows: «Abrir» y «Guardar como» encima de la ventana de la caja, y abrir, cambiar y guardar el Excel
  en Excel antes de importarlo.

**Avance (2026-10-23): Productos en Excel, con lo que encontró la revisión del PR #135.**
- **Un renglón sin código ya no puede cambiar a otro producto que se llame igual:** cada hoja lleva escondida, al final, la
  «Clave interna» de cada variante, y con ella se reconoce el renglón de un producto sin código en su pieza (y sus
  presentaciones). Uno escrito a mano se reconoce por su nombre y su departamento, entre los que no tienen código en su pieza
  (como los deja el Excel); si son dos, se ignora con su porqué. Si el código de un renglón ya es de otro producto que el de su
  clave (lo pasaron a otro, o se juntó con otro después de exportar), se ignora y se dice. Un código nuevo en el renglón de un
  producto que no tenía, se le pone a él.
- **Un Excel exportado antes no regresa lo que se cambió después:** guarda escondida la versión del catálogo con que se exportó.
  Un producto que cambió después (en su ficha, en otra caja, con «Cambiar precios» o con otro Excel) va aparte, en «Cambiaron
  después de exportar este Excel», con lo que cambió (cada precio con lo de antes y lo de ahora; lo demás, qué fue: sus datos,
  su variante, sus códigos, sus presentaciones, el nombre de su departamento o de su marca), y lo que el Excel le haría no se
  aplica, salvo que se elija «Aplicarlos de todos modos» después de verlo (entonces van primero y resaltados). Un Excel que no dice
  de cuándo es (de antes, o hecho en otro lado) pone así a todos los que ya existen; lo nuevo sí se da de alta.
- **«Se vende» es de todo el producto:** si una variante de un producto que no se vendía dice «Sí», el producto vuelve a venderse
  con solo las que lo dicen (las demás, como diga su renglón; sin renglón, siguen sin venderse; la vista lo dice); si todas quedan
  en «No», el producto deja de venderse.
- **La vista trae todo,** sin el tope de 500, de 50 en 50; primero y resaltado lo que conviene revisar: precios que bajan o que
  regresan a como estaban, lo que deja de venderse o vuelve a venderse, lo que cambia de departamento y los códigos que se quitan.
- **Aplicar aparta la base solo para guardar:** todo se lee y se arma antes, sin seguir el catálogo entero (solo lo que cambia);
  ya apartada, se revisa que el catálogo siga como cuando se leyó (si no, no se aplica y se vuelve a ver) y se guarda. Medido en
  la PC de desarrollo con todos los precios cambiados: con 10,000 variantes la base queda apartada 1.3 s, y una venta de otra
  caja que llega en ese momento espera eso (se va a su bandeja si espera más de 2.5 s); con 6,000, 0.8 s. Antes estaba apartada
  mientras se armaba (de 1.3 a 2.1 s) y mientras se guardaba (2.4 s con todo el catálogo seguido). Aplicar completo, 3.2 s con
  10,000 (antes 4.9 s).
- **La bitácora guarda lo completo:** con su renglón, lo de antes y lo que quedó de cada producto (también lo que se quitó:
  códigos, escalas, la marca…), los nuevos y los departamentos y marcas dados de alta. En Configuración › Bitácora, el renglón de
  una importación trae «Lo que cambió (Excel)».
- **El archivo se revisa antes de abrirlo:** se descomprime contando lo que de verdad trae (hasta 32 MB; el zip puede mentir lo
  que pesa), y se cuentan los renglones de cada hoja y las celdas con datos (hasta un millón) antes de que ClosedXML lo cargue
  entero; el servicio no recibe más de lo que ocupa el Excel más grande que se acepta. Lo más grande que se deja abrir tarda unos
  3 s y ocupa unos 50 MB.
- **Lo demás:** un precio de 28 cifras escrito como texto se ignora con su porqué (antes, un error del servicio); las
  presentaciones de un kit o un cobro de terceros no se cambian desde Excel; dos códigos que solo cambian en mayúsculas y que ya
  existen así hacen ida y vuelta; «0,500» es coma de decimales (antes se leía 500); una caja con precio propio desde 2 hace ida y
  vuelta, y sin la hoja «Presentaciones» el menudeo de su producto cambia igual; un producto sin precio (de eleventa con precio 0)
  cambia lo demás y se queda sin precio hasta que el Excel le ponga uno.
- **En la base:** la tabla `DetallesBitacora` (migración `DetalleDeLaBitacora`), lo completo de cada importación. En el servicio,
  `GET api/cajas/{caja}/bitacora/{renglón}/excel`.
- **Decidido, por revisar** (también en «Decidido mientras el dueño no estaba»):
  - un renglón nuevo siempre es mercancía con inventario (un servicio se da de alta en su ficha);
  - un código nuevo de puros números que con ceros de adelante ya es de otro producto (y no es de 8, 12, 13 ni 14 cifras, que se
    ignoran) se avisa en la vista, con el producto que ya lo tiene;
  - un código con coma o punto y coma no va en «Otros códigos» ni en «Códigos» (ahí separan uno de otro): el encabezado dice
    cuántos, se cambian en su ficha y la importación no los quita;
  - quien no ve costos podría acercarse al costo de un producto probando precios en la vista (dice «debajo del costo» sin decir
    cuánto): se acepta, como en «Cambiar precios» (#132);
  - lo que cambió después de exportar se reconoce por la versión del catálogo; lo que no la sube (el departamento de un
    producto, el nombre de un departamento), por la hora;
  - un producto que se cambió con este mismo Excel (se importó, se volvió a cambiar en el Excel y se importa otra vez) también va
    aparte: se aplica de todos modos;
  - el «Precio» de una presentación es el más bajo de los suyos (el cobro lo toma también para una), desde las que diga;
  - si todas las variantes quedan en «No», el producto deja de venderse y sus variantes se quedan como estaban, para cuando se
    reactive en su ficha.

**Avance (2026-10-17): la red de la tienda en el POS,** como lo pide la [red de la
matriz](arquitectura.md#la-red-de-la-matriz) («En el POS»). Casi siempre que se va el internet de Megacable se cae
también la red local; esto no la arregla (eso es el [arreglo propuesto](arquitectura.md#la-red-de-la-matriz), sin
compras), pero hace que el POS lo aguante, lo diga bien y lo anote:
- **La caja vuelve a encontrar sola a la caja principal** si le cambió la IP (el DHCP del router): si la dirección
  guardada no contesta 30 s, la busca en la red (un paquete por UDP, sin recorrerla) y solo se cambia a la que prueba,
  con la huella de la llave de esa caja y con la llave propia del servicio, que es su caja principal: un reto nuevo
  cada vez, firmado también con la dirección en que llegó, así que otro equipo no puede pasarle la pregunta a la de
  verdad y quedarse en medio. La llave de la caja no viaja. Revisa cada IP que contesta una vez (hasta 64), así que
  respuestas falsas no dejan fuera a la de verdad, y se cambia solo si una sola lo prueba. Guarda la dirección nueva en
  `caja.json` (de un jalón: un apagón a media escritura no lo deja a medias). Mientras la guardada contesta, nada; si no
  la encuentra, busca cada vez más espaciado (hasta cada 5 minutos, con la marca de tiempo de la PC, no la hora) y lo
  anota una vez; «Volver a buscarla», en la franja, busca al momento. El servicio contesta solo a su red local, a lo más
  5 veces por segundo a cada equipo y 200 entre todos, y solo el de la caja principal.
- **La llave propia de la caja principal** (`pos.llave`, junto a la base, fuera de ella y de sus respaldos; en Windows,
  cifrada para esa PC): las cajas la aprenden al darse de alta, o las de antes la primera vez que su dirección de
  siempre prueba quién es. Así, otra PC con una copia de la base (la caja principal de antes, un respaldo en una laptop)
  nunca gana. Después de una caída y al abrir, la caja no manda su llave hasta que la dirección guardada pruebe otra vez
  quién es; mientras, vende con su copia.
- **Avisos de lo configurado por nombre o con WSD:** la impresora de tickets por nombre, compartida desde otra PC o con
  un puerto WSD (la caja de Windows lee el puerto de la cola en el registro) dice «Tickets · configúrala por IP» en el
  estado de arriba y en la entrada; la caja principal por nombre, en Configuración › Acerca de › Red; la PC de eleventa
  por nombre, en la bitácora del servicio.
- **La franja:** el servicio revisa cada 30 s si hay internet (una conexión a 1.1.1.1 y 8.8.8.8 por su IP, 2 s, sin
  cuentas) y si contesta su router, y lo dice en su latido. La caja lo junta con lo suyo: «Sin internet: la venta sigue.
  No desconectes nada.» si llega a la caja principal; «Sin red local: esta caja trabaja con su copia» si no llega; en la
  caja principal sin saber que su router contesta (trabado, o una 169.254 sin puerta de enlace), «Sin internet ni red
  local»; con todo bien, nada. Arriba, el chip «Sin internet» del prototipo. Sin modal y fuera del cobro.
- **La bitácora de red:** cada caja y el servicio anotan solos, con fecha y hora, cuando se pierde y vuelve el internet,
  la caja principal, el router, la impresora de tickets (solo ping) y cada caja (siempre, aunque el archivo del día
  llegue a su tope); los cambios de la IP y de dónde viene, del router y su MAC; el DNS del router trabado, una tormenta
  de difusión y cuándo arrancó la PC; y un resumen cada 15 minutos, que cuenta lo que va y viene (la red lenta, el DNS
  del router, una caja que deja de latir) en vez de una línea cada vez. El Wi-Fi y su señal, solo si se prende su
  detalle. Unos archivos por día (`red-caja-…` y `red-servicio-…`) que se guardan 10 días (lo viejo se quita también al
  cambiar el día), y las últimas caídas, con desde, hasta y cuánto duraron, en Configuración › Acerca de › Red
  ([cómo se lee](pruebas-en-tienda.md#después-de-una-caída-la-bitácora-de-red)).
- **Revisión (2026-10-17):** una revisión aparte no encontró fallas en la prueba de quién es, pero sí siete cosas, ya
  arregladas, cada una con su prueba: la caja principal que arranca sin router ya no dice «no desconectes nada»; otra
  PC con una copia de la base ya no gana (la llave propia del servicio, y con dos que prueban no se cambia sola); un
  equipo de la red ya no detiene la búsqueda con respuestas falsas; la bitácora del servicio se limpia al cambiar el día
  y cuenta lo que va y viene; la búsqueda no se mueve con la hora de Windows; el Wi-Fi solo con su detalle prendido;
  y los clientes de la caja no usan proxy. Además, si se cambia la PC de la caja principal, la caja ofrece darse de
  alta otra vez sin quitarle la venta a quien atiende.
- **Decidido, por revisar** (el dueño no estaba; van a «Decidido mientras el dueño no estaba» al juntarlo con #112):
  - si la caja principal estaba guardada por su nombre y no contesta, la caja se cambia a su IP cuando la encuentra y la
    prueba (en el POS, todo por IP);
  - en la caja principal, sin internet y sin saber que su router contesta (el router trabado, o la PC arrancó sin que
    el router le diera dirección), la franja dice «Sin internet ni red local: esta caja sigue vendiendo», sin «no
    desconectes nada»: la guía de la tienda pide juntar los datos y desconectar el cable del módem. Si su propio
    servicio no contesta (al actualizarse), «El servicio de esta PC no contesta», y ahí ya no sale la franja de la red
    lenta, como no salía el chip;
  - el internet se revisa contra 1.1.1.1 y 8.8.8.8 por su IP (`Red:Internet` lo cambia), el DNS del router con
    `tendawifi.com` (`Red:NombreDelRouter`) y otros equipos con ping si se ponen en `Red:Equipos` (el grabador, el
    módem); en el piloto, también la PC de eleventa, solo con ping. Un equipo que nunca contestó el ping (su firewall)
    no cuenta como caído;
  - la bitácora se guarda 10 días; también la anota la prueba con una persona real (su servicio en la misma PC);
  - «Volver a buscarla» no entra en el orden del tabulador, para no quitarle el foco a la venta: se oprime con el ratón,
    y la caja busca sola de todos modos;
  - la llave propia del servicio va en `pos.llave`, junto a la base y fuera de los respaldos (en Windows, cifrada para
    esa PC): reinstalar o cambiar la PC de la caja principal, o restaurar una copia en la de repuesto, pide dar de alta
    cada caja otra vez. La franja lo ofrece («Dar de alta otra vez», con el PIN del dueño) solo sin nadie en la venta, y
    desde ahí se puede volver sin dar de alta;
  - una caja de antes aprende esa llave la primera vez que su dirección de siempre (la que puso el dueño; si no, con la
    que abrió) prueba quién es, y la guarda en `caja.json`. Ya con la llave, un servicio de antes (sin la prueba) no le
    basta;
  - después de una caída y al abrir, la llave de la caja no sale hasta que la dirección guardada pruebe quién es: al
    abrir, cada llamada espera esa prueba a lo más 3 s y, si no llega, va con la copia;
  - si contestan dos que prueban ser su caja principal (o solo una que sabe de la caja pero no firma con su llave), la
    caja no se cambia sola: la franja dice «Hay dos cajas principales en la red: avisa al dueño» (o «La caja principal
    no probó ser la misma de siempre») y ofrece darla de alta otra vez. La misma PC por cable y por Wi-Fi (la misma
    llave) cuenta como una;
  - si la caja principal ya no conoce a la caja (la quitaron), la pantalla del alta espera a que salga quien atiende;
    mientras, vende con la copia;
  - en la bitácora, las veces que la red se puso lenta van solo en el resumen de 15 minutos; del DNS del router y de las
    cajas que dejan de latir, la primera vez de cada periodo lleva su línea y las demás se cuentan en el resumen; lo que
    se pierde y vuelve, siempre;
  - el detalle del Wi-Fi viene apagado: se prende en `caja.json` de la caja 2 para diagnosticar
    ([cómo](pruebas-en-tienda.md#después-de-una-caída-la-bitácora-de-red)), revisando que no salga la pregunta de la
    ubicación;
  - el servicio contesta por UDP a lo más 5 veces por segundo a cada equipo y 200 entre todos.
- **Falta, en Windows** (el CI y una PC): el Wi-Fi con su detalle prendido (el nombre de su perfil de red, sin pedir el
  permiso de ubicación) y su señal, la MAC del router, el puerto de la cola en el registro, guardar la dirección nueva y
  la llave del servicio en `caja.json`, `pos.llave` cifrado para la PC (y que copiado a otra no sirva) y que un «puerto
  inalcanzable» no corte la búsqueda. **En la tienda, un sábado o domingo:** cambiarle la IP a la caja principal con
  la caja 2 abierta, prender el detalle del Wi-Fi en la caja 2, y la próxima caída de verdad, con la bitácora.

**Avance (2026-10-17): al cobrar, imprimir el ticket, ofrecerlo o no imprimirlo,** como pide la
[propuesta](propuesta-interfaz.md#configuración) en Configuración › Ticket y como cobra eleventa sin ticket con F2
([paridad](paridad-eleventa.md#venta-y-cobro)):
- **Configuración › Ticket › «Al cobrar»,** para toda la tienda y con «Configurar el ticket», como el encabezado y el
  pie: las dos cajas comparten la impresora y los clientes. Tres opciones en un segmento, como en el prototipo, que se
  guardan al tocarlas y quedan en la bitácora: «Imprimir el ticket» (por omisión, lo de siempre), «Ofrecerlo» y «No
  imprimirlo». El «preguntar» de la propuesta quedó en «Ofrecerlo»: nunca se pregunta antes de cobrar, porque F12 ya es
  la confirmación (2026-10-14).
- **«Ofrecerlo»:** se cobra igual y la caja queda lista para el siguiente cliente. El panel del cambio dice «Ticket A-…
  · Imprimir ticket (Ctrl+I)» y, si se vuelve al total con Esc, sigue abajo, junto a «Último», en lugar de «Reimprimir».
  Sale una vez, sin pedir motivo (no es una reimpresión: no había salido), y el panel dice cómo va en la cola. Con el
  primer escaneo del siguiente cliente (o al retomar otro de la espera) deja de ofrecerse y ya no vuelve, aunque se
  quite lo escaneado. Si mientras tanto se reimprime con su motivo («/»), tampoco: no queda una copia más sin motivo; ni
  si se cancela o se devuelve algo de esa venta (saldría completo el ticket de una venta cancelada), y entonces su
  cambio también deja el panel. Con el ratón, «Imprimir ticket» y «Volver al total» regresan el cursor al cuadro de
  captura, como Ctrl+I y Esc. Sin impresora, Ctrl+I lo enseña en pantalla.
- **«No imprimirlo»:** a la impresora no le llega nada y el panel dice «Ticket A-… sin imprimir». Si el cliente lo pide,
  «Reimprimir» (abajo o en «Ventas del día»), con su motivo, como toda reimpresión. Sin conexión no se puede reimprimir:
  lo que se cobra con la copia de la caja (sin conexión o con la red lenta) se ofrece, como con «Ofrecerlo».
- **Lo que sale siempre:** lo fiado, porque el ticket lleva «SU CUENTA» (lo que debe y hasta cuándo paga) y el cliente
  se lo lleva. El ajuste es solo del ticket de la venta al cobrar: los comprobantes de devoluciones y cancelaciones, de
  entradas y salidas de efectivo y de abonos, el estado de cuenta, el corte, las reimpresiones y el ticket de prueba
  salen como siempre.
- **El cobro no espera nada más:** lo que se hace con el ticket llega con el ticket del cobro (en línea, lo de la
  sucursal en ese momento; sin conexión, lo de la copia de la caja, que lo trae con lo que cambió). Sin papel no va el
  pulso del cajón (va al principio del ticket; en la tienda no hay cajón). La base guarda el ajuste en
  `ConfiguracionesTicket` (migración `TicketAlCobrar`); las que ya existían siguen imprimiendo.
- **Decidido, por revisar** (el dueño no estaba): para toda la tienda y no por caja; lo fiado como la única excepción
  del ticket de venta; reimprimir después sigue pidiendo motivo; sin papel no se abre el cajón; Ctrl+I como su tecla;
  sin conexión, «No imprimirlo» se ofrece como «Ofrecerlo» (sin la caja principal no hay reimpresión; de la revisión del
  PR #118).

**Avance (2026-10-22): lo chico que faltaba para igualar a eleventa,** las filas «Por confirmar» de la
[paridad](paridad-eleventa.md#venta-y-cobro): eleventa lo tiene y falta ver si la tienda lo usa. El dueño pidió el
2026-10-22 seguir hasta que el POS sea como eleventa, así que se hizo ya, cada cosa chica y sin cambiar lo que ya
funciona:
- **Ins, «Varios»:** como en eleventa, pide la cantidad (con las reglas de `5*código`) y luego el código, escaneado o
  escrito; Enter lo agrega y Esc lo cancela. El cursor se queda en el cuadro de captura, así que lo que escanea el
  lector siempre es el código, también si llega mientras se abre el panel. El artículo común sigue en Ctrl+P.
- **F4 al cobrar, la nota del ticket:** hasta 80 letras (dos renglones del ticket de 80 mm). Se guarda con la venta
  (migración `NotaEnElTicket`) y sale en el ticket, en sus reimpresiones y en «Ventas del día», también sin conexión y
  en la espera. En el piloto se queda en el POS: no se sabe cómo guarda eleventa `VENTATICKETS.NOTAS`.
- **El ticket que no salió se imprime sin motivo:** con «Ofrecerlo» o «No imprimirlo» al cobrar, o «No imprimirlo» en la
  cola, la venta guarda que su ticket no salió (migración `TicketSinImprimir`) y «Ventas del día» ofrece «Imprimir», sin
  motivo ni el permiso de reimprimir; queda en la bitácora como primera impresión. Después ya es «Reimprimir», con su
  motivo.
- **Cancelar una entrada o salida equivocada (F7/F8):** debajo del panel, las del turno, con «Cancelar» para quien tiene
  el permiso nuevo «Cancelar una entrada o salida» (en «Efectivo y corte»), con motivo, en su caja y en su turno, antes
  del corte (migración `CancelarMovimientos`). Va a la bitácora, abre el cajón, y el corte ya no la cuenta y dice
  cuántas se cancelaron. En el piloto no: van a eleventa y no se sabe cómo anota una cancelada; la pantalla lo dice.
- **«Respaldar ahora»:** Configuración › Respaldos, con «Configuración de la tienda»: el último, dónde se guardan y una
  copia en ese momento con el mismo `ServicioRespaldos` de la diaria (la copia en línea de SQLite, también lo que sigue
  en el -wal), que dice dónde quedó y cuánto mide y va a la bitácora. Restaurar desde la pantalla no: es más delicado y
  se diseña aparte.
- **Revisión del PR #133 (2026-10-22):** el corte Z ya no se cruza con una cancelación (lee todo dentro de su
  transacción); Ctrl+I espera a la caja principal y «No imprimirlo» ya no marca sin imprimir lo que salió después; el
  ticket no le manda a la impresora caracteres de control de ningún texto libre; «Varios» no pierde lo escrito (F11 por
  error) ni lo escaneado («3*otro»; sin copia, el panel primero) y F6 o F12 esperan su renglón; F4 en el abono vuelve a
  ser Inventario; la nota no se cambia con el cobro en camino; una cancelación cuya respuesta se pierde se termina con
  Enter, sin cancelar dos veces; «Respaldar ahora» va en segundo plano y no deja temporales; el historial dice las
  canceladas.
- **Decidido, por revisar:** en la tabla de [abajo](#decidido-mientras-el-dueño-no-estaba-2026-10-17).

**Avance (2026-10-23): restaurar un respaldo desde la pantalla,** la última parte de la fila «Respaldo al salir, respaldar
ahora y restaurar» de la [paridad](paridad-eleventa.md#configuración-usuarios-y-equipo). Hasta hoy, si la base se dañaba en un
apagón, el POS solo decía «hay que restaurar el respaldo de antes del apagón», y nadie podía hacerlo sino copiando archivos a
mano. Ahora ([cómo funciona](arquitectura.md#respaldos); [pasos](pruebas-en-tienda.md#restaurar-un-respaldo)):
- **Configuración › Respaldos › «Restaurar un respaldo»,** como en el prototipo («Elegir respaldo…»), para quien tiene
  «Configuración de la tienda», con su PIN otra vez (con los mismos intentos que al entrar; el que no es queda en la
  bitácora). La lista dice cuándo es cada respaldo, si es diario, de un corte Z o de «Respaldar ahora», y cuánto mide; si la
  base se dañó, señala el de antes del apagón. «Restaurar este» dice lo que se pierde (lo de después del respaldo; los
  turnos abiertos tendrán sobrante), que la base de ahora no se borra y que las cajas venden sin conexión mientras, y lo que
  tengan por subir sube después; en el piloto, qué pasa con eleventa.
- **La caja principal se reinicia sola:** deja el pedido, se detiene con calma y sale con el código 1, y Windows la vuelve a
  arrancar (las acciones de recuperación de `instalar-servicio.ps1`). Al arrancar, antes de abrir la base: revisa el respaldo,
  aparta la base de antes con su -wal, su -shm y sus marcas en `antes-de-restaurar-<fecha>` (nunca la borra), pone el
  respaldo y migra; lo anota en la bitácora. Si se va la luz a la mitad, sigue donde se quedó. La pantalla espera sola a que
  vuelva y dice cómo quedó. Sin servicio de Windows (el navegador), se restaura al volver a arrancar y se puede cancelar.
- **Las cajas:** la base de su copia cambia en cada arranque, así que bajan la copia completa; antes de subir lo suyo le dicen a
  la caja principal su turno abierto (si se perdió, se vuelve a dar de alta con el mismo Id y lo vendido sin conexión entra
  ahí) y su último folio (los folios ya impresos no se vuelven a dar). Lo de la bandeja sube una vez, por su Id.
- **El piloto:** restaurar no toca eleventa. Lo que el puente ya había mandado no se manda dos veces: cada intento lo busca
  allá por su marca. Lo pendiente queda como «ya se intentó», así cancelar aquí, dejar por revisar, la lectura de las
  existencias y la búsqueda de folios también lo buscan allá antes. Probado con el Firebird de prueba.
- **Si el servicio ni arranca:** `restaurar.ps1`, como administrador, junto al servicio en `C:\Program Files\PapeleriaPos\Servicio`:
  enseña los respaldos, pregunta cuál, aparta la base, pone el respaldo, arranca el servicio y espera a que conteste (el
  servicio revisa la base restaurada). Va en el paquete y en la prueba de los scripts en Windows (`instalacion.yml`), con el
  reinicio solo de la caja principal desde la API y una base que ni deja arrancar al servicio.
- **Revisión del PR #136 (2026-10-24):** un apagón o el disco lleno en cualquier paso ya no dejan al servicio sin arrancar (si
  se cortó justo después de poner el respaldo, sigue con él; si el respaldo ya no se puede poner, la base de antes regresa a su
  lugar); antes de tocar nada se revisa que quepa; un pedido que no se lee no hace arrancar con una base vacía; el respaldo pasa
  la revisión completa y no se pone uno de una versión más nueva; el turno que una caja abrió después del respaldo no se olvida
  (se da de alta solo al cerrarse el de antes); la caja dice su último folio antes de volver a cobrar en línea; el puente ya no
  le cambia en eleventa el folio impreso a lo que vuelve a mandar; la pantalla deja de esperar si la caja principal vuelve con
  un error; y al volver se hace el respaldo «Al restaurar». `restaurar.ps1` revisa el espacio y, si algo falla, regresa la base
  y deja el servicio como estaba.
- **Decidido, por revisar:** en la tabla de [abajo](#decidido-mientras-el-dueño-no-estaba-2026-10-17).

**Avance (2026-10-24): «Agregar inventario», como en eleventa,** la fila «F4: agregar inventario y ajustes» de la
[paridad](paridad-eleventa.md#inventario). La copia de la base de eleventa del 2026-10-24 dice cómo la usa la tienda: todo el
día (unas 7 entradas, de 7:00 a 22:00, casi todas en la caja principal), siempre de un solo producto, sin proveedor ni orden
de compra y con el costo de cada uno. Con «Recibir mercancía» cada una sería una compra abierta que alguien tendría que costear
y cerrar con la nota del proveedor:
- **La tarjeta, junto a «Recibir mercancía»** (que sigue igual para las compras de un proveedor): el código (escaneado,
  escrito o «Buscar por nombre», como en las otras tareas) y Enter; se ve el producto, su variante y lo que hay (no es a
  ciegas: eleventa también lo enseña); «Cuántos llegaron» y Enter, y queda lista para el siguiente con el cursor en el
  código. Esc regresa a las tareas (mientras se guarda, espera la respuesta). El costo de cada uno, ya puesto con el de ahora
  (el promedio; sin existencia, el último que se conoce), solo para quien ve los costos; los demás agregan al costo de ahora. Abajo, «Lo
  agregado hoy» de la sucursal: cuándo, qué, cuántos, quién y, con el permiso, el costo de cada uno. No hay deshacer: se
  corrige con un ajuste, como en eleventa, y la página lo dice.
- **En el servicio, todo junto** (`RegistroAgregarInventario`, migración `AgregarInventario` con la tabla
  `EntradasInventario`): la existencia, el costo promedio como lo deja una compra (el mismo movimiento del kardex con lo que
  vale lo que entra; ninguna fórmula nueva), su movimiento y la bitácora («Agregó 24 «…» (había 6, quedan 30). Costo: $10.00 →
  $10.80», lo del costo solo si cambió). Con el mismo Id (lo pone la caja), una sola vez, también si llegan dos a la vez. La
  existencia sube su versión y llega a las cajas con su aviso, como la de un ajuste.
- **El movimiento es un tipo propio, «Agregar inventario»** (al final de `TipoMovimiento`; la base lo guarda por su nombre,
  sin migrar nada): el kardex de la ficha y los últimos movimientos del producto solo traen el tipo, y filtrar «Compras» o
  contar lo que llegó por tipo lo habría mezclado con las compras de un proveedor. Inventario › Movimientos, su Excel y el
  kardex de la ficha (que ahora también dice quién hizo cada movimiento) lo dicen «Agregar inventario», con cuántos y quién;
  se filtra aparte. Lo que vale el inventario sube lo que vale lo que llegó, y el resumen de la temporada lo cuenta en lo que
  llegó, como una compra.
- **El permiso «Agregar inventario»** (el 41, al final), en Inventario junto a «Recibir mercancía a ciegas», solo «Puede» o
  «No» (no hay paso para pedir la autorización: «o puede o no puede»). Al llegar, «Puede» a quien tenía «Recibir mercancía a
  ciegas» en «Puede» (de inicio, el cajero, el encargado y el dueño) y «No» a los demás, también en los de defecto
  (`MigracionPermisos`, `PermisosDeRoles.Sigue`). El servicio lo revisa y la tarjeta no sale sin él. Cambiar el costo pide
  además ver los costos (como en la ficha: «Compras: la nota y los costos» o «Ver costos, utilidad y margen»): sin eso, el
  servicio rechaza el costo que mande una caja, no solo lo esconde.
- **En el piloto con eleventa** no se ofrece (el inventario va en eleventa) y el servicio lo rechaza con el mismo aviso que
  los ajustes; el permiso va primero.
- **Revisión del PR #138 (2026-10-24):**
  - **Un solo «último costo» para todo el POS** (`UltimosCostos`): el más reciente entre el último de un proveedor y el de lo
    último agregado con costo. Sin él, un producto que solo entra con «Agregar inventario» (casi todo en la tienda) se vendía
    sin existencia a $0 de costo, un ajuste hacia arriba entraba a $0, y lo que se agregaba después «al costo de ahora» inflaba
    el promedio. Lo usan la venta, los ajustes, las mermas, los conteos, abrir un paquete, las promociones, la temporada, lo que
    llega sin nota, el sugerido y el diagnóstico. No se inventa un proveedor. Lo agregado a $0 porque no se conocía ningún costo
    no cuenta como costo; un $0 escrito, sí.
  - **Los números, con la regla del POS** (la de los productos en Excel): en «Cuántos llegaron» y en el costo, el punto es el
    decimal y la coma solo separa los miles. Antes, en la misma pantalla, la coma era decimal en uno y de miles en el otro:
    «12,50» de costo entraba como $1,250.00 y «1,000» metros como un metro. Ahora «1,000» son mil y una coma que podría ser de
    decimales se pide con punto: «Los centavos van con punto: 12.50».
  - **Si se pierde la respuesta,** lo mismo (producto, cuántos, costo, quién y caja) se manda con el mismo Id hasta que el
    servicio conteste, también al salir con Esc y volver: no se agrega dos veces. La página dice que no se sabe si se guardó,
    vuelve a leer «Lo agregado hoy» y pide revisarlo antes de repetir. El mismo Id con otro contenido se rechaza (409). Esc
    mientras se guarda espera la respuesta; si se sale a otra página, lo que contestó se dice al volver a la tarea.
  - **Un código escaneado en «Cuántos llegaron» o en el costo** no se toma como número: caja.js reconoce el ritmo del lector
    (`data-rafaga`), como en el cobro, deja el campo como estaba y la página lo toma como el siguiente producto (lo escrito para
    el de antes no se agrega, y lo dice). De 1 a 3 caracteres no se distingue de alguien que teclea rápido.
  - **La existencia que se lee para escribirla, con el candado de escritura tomado** (como ya lo hacía «Agregar inventario»):
    ajustes, mermas, cerrar una compra, el conteo del día, abrir un paquete y la depuración. Antes la leían sin él, y lo que otra
    caja agregaba o vendía entre la lectura y la escritura se perdía en la tabla de existencias (el kardex sí lo tenía).
- **Decidido, por revisar:** en la tabla de [abajo](#decidido-mientras-el-dueño-no-estaba-2026-10-17).

**Avance (2026-10-24): el dinero de todas las pantallas, con la regla de los números del POS,** lo que quedó en
«Recomendaciones» con la revisión del PR #138. Hasta hoy la caja le quitaba la coma al dinero (`Formato.LeerPesos`): «12,50» se
leía $1,250.00 sin avisar, en «Pagó con» (un cambio de más de mil pesos), en el fondo, en el corte (un sobrante), en los
precios… Ahora:
- **Una sola regla, la de los productos en Excel y la de «Agregar inventario»** (`Formato.LeerNumero`, sobre
  `LecturaDeCeldas.NumeroDeTexto`): el punto es el decimal y la coma solo separa los miles, de tres en tres («1,250» son mil
  doscientos cincuenta pesos y «1,250.50», con centavos); «12.5» son $12.50 (con tres decimales, como «1.250», ya no: la
  revisión de la coma, abajo). Una coma que podría ser de
  decimales («12,50», «1,5», «0,50», «1.234,50») no se adivina ni se cobra: «Los centavos van con punto: 12.50 (la coma solo
  separa los miles: 1,250.00)», con lo escrito ya corregido. En la caja tampoco se adivinan los espacios por dentro («12 50»);
  la importación del Excel sigue igual (ahí se toleran los de los miles).
- **Dónde:** todo el dinero que se escribe en la caja. En la venta, «Pagó con» y los montos de tarjeta, transferencia y
  crédito, Ctrl+E, el artículo común, el alta rápida, el descuento (también en porcentaje: va en el mismo campo) y las
  impresiones por cobrar; el abono («Cuánto abona» y su «Pagó con»), las entradas y salidas, el fondo al abrir el turno y el
  efectivo del corte; el crédito del cliente (lo que se le devuelve, su límite y los ajustes); en Productos, los precios de la
  ficha, cambiar precios de varios (también en porcentaje), las promociones, el mayoreo por revisar, la depuración y los
  precios de la temporada; en las compras, el importe del renglón y, en la revisión de la nota, el importe y el precio del
  producto nuevo; en la Configuración, los montos de la tienda y de las alertas; y los límites de los permisos.
- **En el cobro**, el aviso sale bajo «Pagó con», donde está el cajero; «Cobrar» no se puede, y ni Enter ni F12 cobran: la venta
  sigue como estaba. La protección del lector y lo que hace F12 no cambian. En el abono, un «Pagó con» que no es dinero ya no se
  toma como exacto sin decirlo. En el corte, el aviso sale ahí mismo mientras se escribe, y Enter no cierra el turno.
- **Lo que no es dinero** (las cantidades de la venta y del inventario, y los porcentajes en su propio campo), en el avance que
  sigue.
- **Decidido, por revisar:** en la tabla de [abajo](#decidido-mientras-el-dueño-no-estaba-2026-10-17).

**Avance (2026-10-24): las cantidades y los porcentajes, con la misma regla que el dinero,** lo que quedó en
«Recomendaciones» al hacer lo del dinero. No eran iguales: la venta le quitaba la coma a la cantidad («2,5*código» cobraba 25
piezas, «1,5» por ciento eran 15) y el mostrador la tomaba como decimal («2,5» eran 2.5, y «1,000», una pieza). Ahora:
- **Una sola regla en toda la caja** (`Formato.LeerCantidad`, sobre la misma lectura que el dinero y el Excel): el punto es el
  decimal y la coma solo separa los miles, de tres en tres («1,000*código» son mil). Una coma que podría ser de decimales
  («2,5», «1,5», «12,50») no se adivina: «Los decimales van con punto: 2.5 (la coma solo separa los miles: 1,000)». Las
  fracciones, como antes, solo donde la unidad las admite (metros, kilos, litros, o lo que da piezas enteras de un paquete); lo
  que va entero (las piezas de «Recibir mercancía», lleva y paga de una promoción, el plazo, los paquetes del sugerido, las
  etiquetas) no lleva decimales.
- **La venta:** «N*código», «N*» (la cantidad del renglón), la búsqueda con «3*», un número antes de un rápido (Alt+1 a Alt+6) o
  de F11, «Varios» (Ins) y el mostrador leen igual. Lo rechazado no agrega nada ni pregunta a la caja principal (ni
  «buscando…»), y regresa al cuadro de captura con su código, para corregirlo ahí: el código no se pierde. El aviso sale bajo el
  cuadro (en «Varios» y en el mostrador, en su panel). La protección del lector y lo que espera su respuesta no cambian. (Con la
  revisión de la coma, abajo: regresa solo si el cuadro está vacío, y en «Varios» se queda en su panel.)
- **Lo demás:** el conteo del día, el conteo completo (también desde el celular, `/conteo`), ajustes y mermas, abrir un
  paquete, recibir mercancía y la compra (el conteo, la nota, lo que llegó sin estar en el catálogo, la revisión de la nota),
  las órdenes de compra, el sugerido, el artículo común, las devoluciones, el contado de la temporada, la ficha (desde cuánto,
  cuánto contiene, el mínimo y el máximo), el mayoreo por revisar, la depuración, los rápidos, las etiquetas; y los porcentajes:
  el descuento del cliente, el margen mínimo, el de las promociones y el de la tinta.
- **Decidido, por revisar:** en la tabla de [abajo](#decidido-mientras-el-dueño-no-estaba-2026-10-17).

**Avance (2026-10-25): la revisión de la coma** (las dos de arriba, en el PR #138). Lo que encontró y cómo quedó:
- **Ctrl+D en porcentaje tomaba «$5» como 5 %** (abre en porcentaje): con un ticket de $1,000 eran $50 de descuento, no $5. Ahora
  un porcentaje no lleva «$»: «Escribe el porcentaje sin «$»: «$5» son pesos. Para descontar pesos, elige «Monto ($)»», y no se
  aplica nada. Igual en cambiar precios de varios, el límite del descuento en los permisos, el descuento del cliente, el margen
  mínimo y el de las promociones (que además ya no se cae con un número enorme).
- **Lo rechazado regresaba al cuadro de captura sin ver qué tenía:** si la cola de los escaneos iba ocupada (una palabra que se
  le pregunta a la caja principal, un cobro con el Wi-Fi lento), pisaba lo que el lector ya tecleaba, o se le pegaba. Ahora
  regresa solo si el cuadro está vacío, seleccionado: un escaneo lo reemplaza, nunca se le pega (si el cursor ya estaba en
  «Pagó con», ahí se queda). Mientras siga ahí, F12 y el
  Enter de «Pagó con» no cobran: «Corrige o borra lo del cuadro antes de cobrar: «2,5*7501…» no se agregó», bajo el cuadro y
  en el cobro, y el cursor regresa al cuadro. Si ya no está (un escaneo lo reemplazó, o el cuadro no estaba vacío), se sigue
  viendo bajo el cuadro y en el cobro («no se agregó a este ticket») aunque entren otros, sin impedir cobrar, hasta volver a
  escribir ese código, borrarlo, Esc o el ticket siguiente. La protección del lector en caja.js no cambia.
- **En «Varios»,** la cantidad rechazada ya no regresa al cuadro (el siguiente escaneo se le pegaba y el que esperaba entraba
  con una pieza): se queda en su panel, en el paso de la cantidad, con su aviso. El código que espera sigue esperando: otro
  escaneo no lo mete con una pieza adivinada ni entra (lo dice), y Enter sin nada no es «una»; con la cantidad buena (o
  «N*el mismo código») entra. Lo mismo con la fracción de algo que se vende por pieza.
- **Los enteros tomaban «1.000» como 1** (y «12.000» como 12, «3.0» como 3): un entero no lleva punto. «Va entero, sin punto:
  si son 1,000, escríbelo 1000 o 1,000», en recibir mercancía, el conteo de una compra, el plazo del crédito, la Configuración,
  la impresora, lleva y paga de las promociones, el sugerido y las etiquetas.
- **«1,000.» se rechazaba** con el aviso de los centavos («1000.» sí pasaba): ahora son $1,000.00.
- **Tres decimales en el dinero** («1.500») se leían $1.50: el punto también podría ser de los miles (en el corte a ciegas, un
  faltante enorme a cargo del cajero). Ahora no se adivinan en ningún campo de dinero: «Si son 1,500 pesos, escríbelo 1500 o
  1,500; los centavos van con dos decimales».
- **En Etiquetas y en el Sugerido,** escribir bien un número borraba cualquier error que hubiera (del servicio, de otra cosa):
  ahora solo se quita el aviso de cómo se escribe.
- **Decidido, por revisar:** en la tabla de [abajo](#decidido-mientras-el-dueño-no-estaba-2026-10-17).

**Avance (2026-10-17), entrega 13, parte 1: lo que se señala,** como en la
[propuesta](propuesta-interfaz.md#lo-que-se-señala-exhibidos-y-temporada) y el
[prototipo](propuesta-interfaz/prototipo.html), todavía sin las fotos (en su lugar, las iniciales del producto):
- **Exhibidores y temporadas, en la base:** cada uno con sus lugares de arriba abajo («Repisa de arriba», «Mesa de la
  entrada») y los productos de cada lugar de izquierda a derecha. La temporada tiene un día y mes de inicio y de fin que
  se repiten cada año; Navidad cruza el año. La migración deja «Mostrador», con «Repisa de arriba» y «Repisa de abajo»
  vacías, y las temporadas del dueño, cada una con «Mesa de la entrada»: 15 de septiembre (del 1 al 16 de septiembre),
  Todos Santos (del 16 de septiembre al 5 de noviembre), Navidad (del 20 de noviembre al 1 de enero) y Primavera, sin
  fechas: sin fechas no sale en la venta. El 16 de septiembre corren dos.
- **Ctrl+M en la venta** (también en la barra de teclas y en «/»): un panel a la derecha, como los demás, sin tapar el
  ticket. Primero las temporadas que corren hoy y luego los exhibidores, cada lugar con sus productos: el lugar de la
  foto, el nombre y el precio; la mesa de la temporada de 3 en 3, más grandes, y la vitrina de 4 en 4. Tocar uno lo
  agrega; con un número antes en el cuadro, esa cantidad. El panel se cierra y queda el total, listo para F12. El cursor
  se queda en el cuadro de captura: las flechas eligen la pieza, Tab cambia de exhibidor o temporada y Enter agrega la
  elegida. Lo que escanea el lector con el panel abierto entra al ticket como siempre, nunca como cantidad. Sale de la
  copia de la caja, sin la red: también sin conexión.
- **En el verificador (F9):** Ctrl+M (o su botón) abre el mostrador con el cuadro en ámbar; tocar una pieza, o escanear,
  solo enseña su precio y su existencia, y «Agregarlo al ticket» la agrega.
- **El chip de la temporada:** mientras corre, arriba de la venta, con su nombre; abre Ctrl+M en ella. Al terminar sus
  fechas se quita solo (se revisa cada minuto y cuando cambia la copia). En las páginas de atrás no sale.
- **Acomodar,** en el mismo Ctrl+M, para quien tiene «Productos, precios y etiquetas»: se busca por nombre o se escanea
  y Enter, y entra después de la pieza elegida («Agregar aquí» lo pone al final de un lugar); Shift y las flechas lo
  mueven, Supr lo quita. Cada cambio se guarda al momento en la caja principal y llega a todas las cajas. Al acomodar
  también salen las temporadas que no corren, para prepararlas antes.
- **Configuración › Mostrador y temporadas:** «Exhibidores» y «Temporadas», con el mismo permiso: nuevo, el nombre, las
  fechas («del 16 de septiembre al 5 de noviembre», «16/9 al 5/11» o «el 30 de abril») y los lugares (agregar, cambiar
  el nombre, subir, bajar y quitar: sus productos pasan al lugar de al lado). Quitar un exhibidor o una temporada lo
  oculta. La bitácora anota de cada exhibidor y temporada el alta, el nombre, las fechas y si se quitó; el acomodo y los
  lugares, no. Sin conexión no se cambia: se dice.
- **En la copia de cada caja:** suben la versión del catálogo y llegan con lo que cambió, toda la lista cuando cambia
  algo (es chica). La copia pasa al formato 3: una caja cuya copia no los trae baja la completa una sola vez. La prueba
  de que la copia con los cambios encima queda igual que la completa ya los incluye.
- **En el piloto con eleventa** se acomoda igual: el acomodo es solo del POS y no toca lo que trae la lectura.
- **La base de la prueba** (`preparar-prueba`) ya trae productos en el mostrador y en cada temporada.
- **Decidido mientras tanto, por revisar con el dueño:** acomodar en Ctrl+M (como el prototipo) y no en Productos; el
  permiso «Productos, precios y etiquetas», sin autorización; los nombres de los lugares que deja la migración; que sea
  el mismo en todas las cajas y sucursales; y que con el panel abierto un número de hasta 4 cifras y Enter sea la
  cantidad de la pieza elegida, salvo que sea el código de un producto («45»): ese se escanea, y «45*» siempre es la
  cantidad. Al tocar una pieza, lo escrito solo cuenta si es una cantidad de hasta 4 cifras (un código que se quedó en
  el cuadro no).
- **Para las partes que siguen:** las fotos (desde la app Android o la PC), la hoja de la temporada y las tarjetas de
  precio, empezar y terminar la temporada con el precio del año pasado, y lo más preguntado.

**Avance (2026-10-17), entrega 13, parte 2: las fotos de los productos,** como en la
[propuesta](propuesta-interfaz.md#lo-que-se-señala-exhibidos-y-temporada) (punto 7):
- **Una por producto** (por variante: la de cada color o tamaño), la que sale en Ctrl+M, en la lista de la búsqueda y en el
  verificador. Subir otra la reemplaza; también se quita. La pone o la quita quien tiene «Productos, precios y etiquetas»,
  sin volver a escribir su PIN; el servicio lo revisa y queda en la bitácora («Puso la foto de «…» (desde el celular)»).
- **Se guarda chica:** el servicio revisa que sea una foto (JPEG, PNG, WebP, GIF o BMP, de hasta 15 MB), la endereza como
  se tomó (el celular en vertical) y la deja en un JPEG de a lo más 240 píxeles por lado, completa (sin recortarla) y unos
  15 KB o menos; lo transparente queda blanco. La original nunca se guarda. Medido aquí: fotos de 2 a 10 MB quedan de 4 a
  6 KB, en 15 a 100 ms. Con 300 fotos, menos de 5 MB.
- **Sin gastar de más en la caja principal** (de la revisión: un PNG en blanco de 300 KB que decía medir 10,000 × 10,000
  ocupaba 900 MB al leerlo, y un JPG progresivo así, 600). Antes de apartar memoria se revisa lo que dice medir: la foto JPG
  de una cámara o un celular (de un solo barrido) se lee ya reducida y va hasta 100 megapíxeles; lo que se lee completo
  (PNG, WebP, GIF, BMP y el JPG progresivo, que guarda la imagen entera aunque se lea reducida) va hasta 16 megapíxeles; y
  nada que diga medir mucho más de lo que su archivo puede traer. Después se achica a la mitad las veces que haga falta, sin
  copias. Las fotos se preparan de una en una: si llegan varias a la vez, esperan su turno. Lo más que ocupa la más grande
  que se acepta: unos 100 MB por un momento.
- **En la misma base** (pos.db), y no en una carpeta aparte: el respaldo diario y el de cada corte Z las llevan, y restaurar
  uno las regresa como estaban. Cada respaldo pesa unos 5 MB más con 300 fotos.
- **Desde el celular,** en la página del conteo (`/conteo`), sin esperar a la app Android: quien puede ve «Contar» y
  «Fotos». Se escanea o se busca el producto (la lista dice cuáles ya tienen foto), «Tomar la foto» abre la cámara, se ve
  cómo quedó y se guarda; después se escanea el siguiente. El celular la achica antes de mandarla (una de 4 MB viaja como de
  unos 150 KB por el Wi-Fi). El código QR de la página también sale en la ficha del producto («Con el celular…»): en el
  piloto con eleventa, el conteo (donde estaba) no se ofrece.
- **Desde la PC,** en la ficha del producto (Productos, F3), en cada variante: «Elegir una foto…» o Ctrl+V con el cursor en
  el cuadro de la foto (una imagen copiada de una página o de una captura), se ve y «Guardar la foto», o «Quitar la foto».
  Se guarda al momento, aparte de «Guardar» de la ficha.
- **A las cajas, solo lo que cambia:** la copia lleva de qué producto es cada foto y su huella (unos 80 bytes por foto), no
  la foto. Cada caja baja aparte las que no tiene (`api/fotos/{variante}`, de fondo, una a una), las guarda en su base
  (caja-local.db) por el escritor de siempre, en lotes chicos, y quita las que ya no van. Una foto nueva, cambiada o quitada
  sube la versión del catálogo (como acomodar) y llega con lo que cambió, por el aviso; no obliga a la caja a guardar su
  copia entera ni a armar otra vez su búsqueda. La prueba de que la copia con los cambios encima queda igual que la
  completa ya las incluye. La copia pasa al formato 4: cada caja la baja completa una vez después de actualizarse.
- **En la pantalla, de la base de la caja, sin la red:** la pieza de Ctrl+M con foto la enseña en lugar de sus iniciales; la
  lista de la búsqueda, chica a la izquierda; el verificador, grande. Sin foto (o mientras baja), las iniciales, como antes.
  La ventana de Windows se las da a su página de lo que ya bajó; sin conexión se siguen viendo. La caja del navegador en la
  PC de la caja principal las pide al servicio de esa misma PC.
- **En el piloto con eleventa** se toman igual: las fotos son solo del POS.
- **Decidido mientras tanto, por revisar con el dueño:** guardarlas en la base y no en una carpeta; JPEG (lo leen todas las
  cajas, los celulares y la hoja de la temporada que sigue) de 240 por lado, sin recortar; el permiso «Productos, precios y
  etiquetas» (si alguien debe tomar fotos sin poder cambiar precios, se agrega uno propio); una por variante; quitarla sin
  confirmar (se vuelve a tomar), como el logotipo del ticket; Ctrl+V en el cuadro de la foto y no un botón «Pegar» (leer el
  portapapeles pediría permiso al navegador); y que la foto de un producto desactivado o juntado con otro se quede.
- **Falta:** probar en un celular de la tienda (la cámara desde la página, el Wi-Fi) y ver las fotos en la ventana de
  Windows de la caja 2 ([guía del fin de semana](pruebas-en-tienda.md)). La hoja de la temporada y las tarjetas de precio
  (la parte 3) ya pueden usarlas.

**Avance (2026-10-17), entrega 13, parte 3: empezar y terminar la temporada, su hoja, las tarjetas de precio y lo más
preguntado,** como en la [propuesta](propuesta-interfaz.md#lo-que-se-señala-exhibidos-y-temporada) (puntos 3 a 6). Todo en
Productos (F3), con la caja principal; nada de esto viaja en la copia de las cajas:
- **«Temporadas»** (abajo de la lista, para quien tiene «Productos, precios y etiquetas»): arriba se elige la temporada (la
  que corre, primero) y el paso: 1 · Empezar: precios, 2 · Hoja, 3 · Tarjetas y 4 · Terminar. Esc regresa al producto.
- **Empezar la temporada:** la que corre hoy o, si no, la siguiente (Navidad, el 17 de octubre: la del 20 de noviembre al
  1 de enero), con la lista del año pasado: lo acomodado en su mesa, en su orden, cada producto con el precio que tuvo
  entonces, el de hoy y si tiene foto (tocarlo abre su ficha para ponérsela; o con el celular, en la página del conteo). El
  precio de entonces sale de su historial al terminar el primer día de esa temporada (lo que se rebajó al final para sacar lo
  que sobraba no cuenta); si su historial no llega tan atrás (el primer año, con lo que vino de eleventa), del precio de
  menudeo al que más veces se cobró en esa temporada: de este POS, sin lo que se cobró a precio de mayoreo; de eleventa, que no
  dice si fue mayoreo, lo vendido de a una pieza, o si solo hay de varias, el más alto que se cobró (el mayoreo siempre es más
  barato). Quien tiene «Ver costos, utilidad y margen» ve además el costo de
  hoy (el de su última compra; sin compras, el promedio de lo que hay), el margen con el precio de hoy y un sugerido: el más
  alto entre el de hoy y el del año pasado, subido al que deja el margen mínimo (el del departamento o el general) si deja
  menos, a los 50 centavos de arriba; nunca baja un precio. Los demás no reciben esas columnas: el servicio no las manda.
- **Los precios se confirman una vez:** se escribe el de cada uno (Enter pasa al siguiente; «Todos al del año pasado»,
  «Todos al sugerido» o tocar el de un renglón) y «Confirmar los precios» (Ctrl+Enter) los manda todos juntos, en una sola
  transacción: cambian los que cambiaron (con su historial, un renglón en la bitácora con cuántos y cuáles, y las cajas los
  toman con la versión del catálogo) y los demás quedan confirmados como están («Luis confirmó los precios el 10/10»). Las
  mismas reglas que cambiar precios de varios: el mayoreo no se toca y nunca queda igual o más caro que el menudeo, ni un
  paquete más caro que sus piezas; si un precio lo dejaría así, nada se confirma y se dice cuál (la página ya lo marca en
  rojo). Tampoco si un precio cambió mientras tanto (otra caja): lo escrito recuerda el de hoy que se veía al escribirlo, y si
  al volver a abrir la lista ya es otro, el renglón lo marca («el de hoy cambió») hasta escribirlo otra vez. Si la respuesta se
  pierde y se confirma otra vez, lo que ya quedó no se vuelve a cambiar. Al confirmar dice cuántos de los que cambiaron tienen
  tarjeta de precio.
- **La hoja de la temporada:** cada lugar de la mesa con sus productos de tres en tres, cada uno con su foto (sin foto, sus
  iniciales), su nombre, su precio y su código dibujado (también se cobra escaneándolo desde la hoja); a lo que no tiene
  código se le da uno interno, como al imprimir etiquetas. Hoja carta con su título y «Hoja 1 de 2»; un lugar que sigue en
  otra hoja repite su nombre. «Vista previa» y «Imprimir» como la hoja de códigos: la caja arma la página
  (PapeleriaPos.Impresion, HojaDeTemporada) en un marco y la manda a la impresora de inyección o la láser, al 100 %.
- **Las tarjetas de precio:** una por producto, 18 por hoja carta (6.5 × 4.2 cm) con su línea para recortar: el nombre, el
  precio grande y el código para escanearla en lugar del producto (HojaDeTarjetas). Al imprimirlas queda anotado con qué
  precio y qué código salió cada una. En la temporada (paso 3) van marcadas las que no tiene y las que cambiaron; en
  Productos › «Tarjetas de precio» hay tres listas: «Por reimprimir» (su precio de hoy, o su código, ya no es el de la
  tarjeta: el POS dice cuáles; al imprimirlas salen de la lista, y «Ya no tiene» quita la que se tiró), «Lo más preguntado»
  y cada exhibidor o temporada en su acomodo. El botón de Productos dice cuántas hay por reimprimir.
- **Lo más preguntado:** el verificador (F9) cuenta cada producto que enseña (escaneado, escrito o tocado en Ctrl+M), sin
  esperar ni estorbar; sin conexión no se cuenta, como lo que se busca. «Lo más preguntado» enseña lo que más se preguntó en
  los últimos 90 días y no tiene tarjeta: lo primero a lo que conviene ponérsela.
- **Terminar la temporada:** la última que empezó, con el resumen de cada producto de su primer día a hoy: lo que había (al
  empezar, más lo que llegó), lo que se vendió (menos lo devuelto) y lo que quedó, con «se acabó», «no se vendió» o qué parte
  se vendió. Lo que sobró se cuenta en «Contado» (con «Conteo completo de un departamento»; lo vacío se queda como está):
  cada uno se guarda en la caja principal al salir del cuadro (o con Enter), con lo que decía el sistema en ese momento, como
  las capturas del conteo completo; al terminarla entra la diferencia, así lo que se venda mientras se cuenta lo demás (o antes
  de terminarla) sigue contando, y lo contado no se pierde si se cierra la página. Más de tres decimales no es una cantidad: lo
  dice. «Terminar la temporada» guarda antes lo escrito que falte, pregunta una vez y guarda el resumen, que ya no cambia; se
  termina una vez por año. Si la tienda empezó a usar este POS ya empezada la temporada, el resumen va desde ese día y lo
  dice; si ya había terminado, no hay resumen.
- **En el piloto con eleventa:** los precios de lo de eleventa se cambian allá (se ven sin cuadro y se confirman como están;
  lo dado de alta aquí sí cambia), y lo que sobró no se cuenta aquí: el inventario se lleva en eleventa y la página lo dice
  (lo que se hubiera contado fuera del piloto, antes de volver a él, no se aplica). El resumen sí: lo que bajó la existencia con la lectura de eleventa cuenta como vendido en la caja principal, y lo que subió,
  como lo que llegó. La hoja, las tarjetas y las consultas, igual: son del POS.
- **La base:** las migraciones TemporadaTarjetasYConsultas (la temporada de cada año con su resumen, las tarjetas impresas y
  las consultas del verificador) y ContadoDeLaTemporada (lo contado al terminarla, con lo que decía el sistema). Ninguna sube
  la versión del catálogo.
- **Decidido mientras tanto, por revisar con el dueño:** todo en Productos y no en Ctrl+M (el prototipo tenía ahí «Imprimir
  la hoja» y «Tarjetas para la vitrina»: imprimir pide la vista previa y es trabajo de atrás); que empezar sea la que corre o
  la siguiente, y terminar la última que empezó; el precio de entonces al terminar el primer día de la temporada pasada; el
  costo de hoy, el de la última compra; el sugerido, que nunca baja un precio; que el mayoreo no se mueva al confirmar (si
  estorba, se cambia en la ficha) y que se confirme todo o nada; la tarjeta queda anotada al oprimir «Imprimir», aunque se
  cancele el diálogo de la impresora (se vuelve a imprimir desde la misma lista); 18 tarjetas por hoja; contar las consultas
  solo con conexión y 90 días para lo más preguntado; el resumen desde el primer día de la temporada hasta que se termina (lo
  que se venda después de su último día y antes de terminarla, cuenta); terminarla con una pregunta antes (no se deshace); que
  terminarla no quite su aviso arriba de la venta (sigue sus fechas); y en el piloto, lo que bajó con la lectura de eleventa
  como vendido.
- **Falta:** imprimir la hoja y una hoja de tarjetas en la WF-6590 y la L5590 al 100 % y escanear una tarjeta recortada con
  el lector de la caja 2 ([guía del fin de semana](pruebas-en-tienda.md)); ver en la ventana de Windows la vista previa con
  las fotos.

#### Después: el piloto en la caja 2

Mientras se arma el puente con eleventa, la versión unicaja sigue creciendo con la venta completa (entrega 3) y la base
visual (entrega 2). Para el piloto hace falta, en este orden:

| # | Qué | Por qué | Tamaño |
|---|---|---|---|
| 1 | **Leer de eleventa** el catálogo, los precios, el mayoreo y las existencias, cada pocos minutos, y con eso armar la base de la caja 2 | La caja 2 vende con lo mismo que la principal; eleventa sigue mandando | Mediano |
| 2 | **Entender cómo escribe eleventa una venta,** en un eleventa de pruebas con una copia de la base (nunca en la tienda): qué tablas toca, en qué orden, los folios, el turno y el corte | Para escribir como lo hace hoy la caja 2 de eleventa | Mediano |
| 3 | **Mandar cada venta a eleventa,** por la red, como una caja más (Firebird en la caja principal). Con bandeja de salida: si la principal o la red no contestan, la caja 2 sigue vendiendo y manda lo pendiente al volver, sin duplicar | La venta queda en los dos lados aunque se caiga la red de la tienda | Grande |
| 4 | **Cancelaciones, devoluciones, turno y corte** de la caja 2, también en eleventa | Que los cortes y las existencias de eleventa sigan cuadrando | Mediano |
| 5 | **Semanas de prueba contra una copia de eleventa,** comparando la base antes y después de cada venta | Escribir en una base ajena puede descuadrarla | — |
| 6 | **La base de la caja 2 contra apagones** (entrega 10), su respaldo y cómo se actualiza con un arreglo | Desde el primer día de ventas reales | Chico |
| 7 | **En la tienda, un sábado o domingo:** la impresora de tickets que comparten las dos cajas y el lector (qué manda con los códigos de 11 cifras y su ritmo al teclear) | Lo que no se puede simular ([guía](pruebas-en-tienda.md)) | Un fin de semana |
| 8 | **Enseñar** a quien atiende la caja 2 | — | Una tarde |

- **A eleventa va lo que entiende:** la venta, el cobro y lo que descuenta de la existencia. Lo que eleventa no tiene
  (servicios con receta, pedidos, lo que se buscó) se queda solo en la caja nueva.
- **Decidido por el dueño (2026-10-10):** durante el piloto, las altas de productos y los cambios de precio se siguen
  haciendo en eleventa y llegan a la caja 2 con la lectura; y el ticket de la caja 2 lleva el folio de eleventa, para
  que una devolución se pueda hacer en cualquiera de las dos cajas.
- **Decidido por el dueño (2026-10-11):** si la caja principal o el Wi-Fi no contestan en unos 2 segundos, el ticket sale
  con el folio propio de la caja 2 y la venta se manda a eleventa cuando vuelva la red; su devolución se hace en la
  caja 2. La caja no deja de vender por esperar a eleventa.
- **Aclarado por el dueño (2026-10-11):** la compatibilidad con eleventa hace falta porque es el POS que se usa hoy, pero
  la base nueva se concentra en sus propias metas (el máximo rendimiento, etc.) y no se adapta a eleventa. Durante el
  piloto, la caja 2 guarda todo en su propia base y a la caja principal le manda solo lo necesario para que su eleventa
  lo registre como una venta más. Lo de eleventa vive en el puente (`PapeleriaPos.Eleventa` y la bandeja de salida).
  Más adelante habrá una opción para exportar la base a una versión de eleventa.
- **Decidido por el dueño (2026-10-12):**
  - **Solo efectivo en la caja 2 durante el piloto:** tarjeta, transferencia, crédito, saldo a favor y cobro mixto se
    desactivan mientras la caja 2 manda sus ventas a eleventa.
  - **Eleventa no se cierra en la caja 2:** si algo falla, se cambia a eleventa de inmediato. Las dos venden en el mismo
    turno de esa caja.
  - **El corte de la caja 2 se hace en eleventa** y la caja nueva toma ese corte. Por ahora, al intentar el corte o al
    salir, la caja nueva avisa que el corte se hace en eleventa.
  - **Devoluciones y cancelaciones de ida y vuelta:** la caja 2 devuelve tickets cobrados en eleventa, y lo que se
    devuelve o cancela en eleventa de un ticket de la caja 2 regresa a su base.
    - *Mientras tanto (2026-10-17; decidido, por revisar con el dueño):* hasta ver cómo anota eleventa la devolución de
      un ticket de otro turno o de otra caja, la caja 2 solo devuelve los del turno de eleventa de ahora; los demás se
      devuelven en eleventa y llegan solos con la lectura
      ([detalle](migracion-eleventa.md#lo-que-falta-para-el-piloto-diseño-2026-10-12-por-aprobar)).
  - **La regla de adaptación:** lo que solo sirve para convivir con eleventa se distingue de lo que se queda cuando se
    apruebe todo; lo primero vive en el puente y se quita al dejar eleventa.
  - **Al aprobar el piloto, el modo multicaja:** las dos cajas con la caja nueva, para que las dos se sigan
    acostumbrando. Antes hay que revisar las copias de seguridad que eleventa suele hacer al cerrarse.

**Avance (2026-10-10):** el paso 1 está hecho ([cómo funciona](migracion-eleventa.md#la-lectura-de-cada-pocos-minutos-paso-1)).
El servicio de la caja 2 lee eleventa por la red cada pocos minutos, solo leyendo, y pone al día su base: altas,
precios, promociones, costos y existencias. Se probó con la base real, primero toda local con un Firebird 2.5 propio y
después (2026-10-11) desde la caja 2 contra el Firebird 2.0 de la caja principal: lee todo en menos de un segundo.

**Avance (2026-10-11):** el paso 2 va a la mitad ([lo que se sabe](migracion-eleventa.md#cómo-escribe-eleventa-una-venta-paso-2)).
De una copia ya se sabe qué deja una venta en efectivo: el ticket, sus artículos, el inventario y los acumulados del
turno, del día y del departamento. También que el folio lo calcula el programa (último + 1) y que alguna vez se
repitió. Mirándolo trabajar en la caja 2 con `observar-eleventa`, se confirmó que eleventa escribe cada artículo en la
caja principal al escanearlo (con su apartado de inventario), y eso explica sus pausas por Wi-Fi. También se vio qué
escribe al abrir la caja y al cobrar. Falta mirar cancelar, devolver, entradas y salidas, cerrar el turno y el corte,
cuando pasen de verdad.

**Avance (2026-10-11):** del paso 3 ya está la escritura ([cómo](migracion-eleventa.md#mandar-cada-venta-paso-3)). Una
venta en efectivo de la caja nueva entra a eleventa como la escribe una caja de eleventa al cobrar, en una sola
transacción y sin duplicarse si se manda dos veces. Contra una copia de la base real deja lo mismo que dejó eleventa en
la caja 2.

Después, el mismo día, la bandeja de salida: cada venta cobrada entra a la bandeja junto con el cobro y se intenta
mandar enseguida. El ticket sale con el folio de eleventa si contestó a tiempo; si no, con el de la caja 2, y la venta
se manda en la siguiente vuelta. Con eso queda el paso 3. Se probó de punta a punta contra copias, apagando y prendiendo
el Firebird de prueba. Lo siguiente es el paso 4: cancelaciones, devoluciones, turno y corte.

**Avance (2026-10-11):** el paso 4, sin las entradas y salidas de dinero, que quedan para después (lo pidió el dueño)
([cómo](migracion-eleventa.md#cancelar-devolver-y-cerrar-el-turno-paso-4)). De una copia se sacó cómo escribe eleventa
una cancelación, una devolución parcial y el cierre del turno con su faltante o sobrante. La caja 2 los manda por la
misma bandeja, en orden. Se probó contra copias: los cortes de eleventa cuadran con los de la caja 2. Mientras no vayan
las entradas y salidas de la caja 2, el corte de eleventa no las tiene. Falta verlos en vivo en la tienda cuando pasen de
verdad.

**Avance (2026-10-11):** con las entradas y salidas de dinero (F7 y F8), el paso 4 queda completo
([cómo](migracion-eleventa.md#entradas-y-salidas-de-dinero-paso-4)). De la copia se sacó cómo las escribe eleventa: un
movimiento del corte con el comentario, que suma al turno y al día si ese día ya tiene renglón (eso corrige lo que se
había dicho del faltante al cerrar). La caja 2 las manda por la misma bandeja, también las de contingencia y las de antes
de la primera venta, y con eso eleventa cierra el turno con lo contado. Se probó contra copias. Falta ver en vivo una
entrada o salida después de medianoche en un turno que ya vendió ese día.

**En vivo (2026-10-11):** se vieron en eleventa una devolución parcial, una cancelación y un cierre de turno
([qué salió](migracion-eleventa.md#verlo-en-vivo)). La devolución y el cierre salieron como los escribe la caja 2. La
cancelación también le resta lo devuelto al subtotal, y `NUMERO_ARTICULOS` baja solo las piezas, no lo de granel (también
al devolver una parte); la copia lo confirma y la caja 2 ya lo hace igual. Faltan por ver en vivo las entradas y salidas.

**Avance (2026-10-16):** lo que faltaba del puente para el piloto, después del análisis de paridad
([diseño](migracion-eleventa.md#lo-que-falta-para-el-piloto-diseño-2026-10-12-por-aprobar)). Primera parte, en código:
la caja nueva adopta el turno que eleventa tiene abierto en la caja 2 y toma su corte (cierra el suyo como «corte hecho
en eleventa», con lo contado allá); lo que pasa en la caja nueva va al turno de eleventa de su hora, y lo de antes de un
corte que no alcanzó a llegar queda por revisar sin detener lo demás; y los folios repetidos: la venta toma el siguiente
justo al guardar y, si otra caja lo repite después, se reimprime con el folio de la caja y al devolver se elige entre los
dos tickets por la hora y el total (el ticket ya no lleva QR). Probado contra el Firebird de prueba.

Segunda parte, en código: las devoluciones de ida y vuelta. En la caja 2 se devuelve un ticket cobrado en eleventa, leído
en vivo (solo efectivo, 7 días y las reglas de la caja nueva): el dinero sale de la caja nueva y la devolución va a
eleventa por la bandeja. Un ticket de otra caja o de otro turno no se devuelve en la caja 2 sino en eleventa, hasta
ver en vivo cómo lo anota eleventa (2026-10-17, por revisar con el dueño). Lo que se devuelve o cancela en eleventa de
un ticket de la caja 2 entra a su venta con la lectura, sin efectivo (el corte de la caja nueva no lo cuenta), y lo
que quede por revisar se ve arriba en la pantalla de la caja 2. Lo raro que no pasa solo (el turno de eleventa se
cortó antes de mandarlo) se anota a mano allá, y al marcarlo aquí se elige cuál es su anotación: no se adivina.

Tercera parte (2026-10-17), en código: los respaldos de eleventa. Antes de cada escritura y en cada lectura, el puente
revisa que eleventa siga teniendo lo último que le mandó la caja 2 (sus tickets con su folio y su marca, el turno que
adoptó, y que sus contadores no hayan regresado); si no, eleventa se restauró: el puente deja de escribir y de aplicar
la lectura, la pantalla de la caja 2 lo dice, y solo se reanuda a mano, con «Configuración de la tienda» y en la
bitácora; lo que se perdió allá queda por revisar. Y antes de lo primero que escribe cada día, su propio respaldo de
eleventa con `gbak`, en la caja 2 y fuera de OneDrive, con 5 días de historia; sin él no se escribe (se puede quitar
esa condición en la configuración). Probado con un gbak de mentiras y contra el Firebird de prueba.

**Avance (2026-10-21): el paso 6, cómo se actualiza la caja 2 con un arreglo** sin perder su base ni la configuración del
puente ([en la tienda](pruebas-en-tienda.md#actualizar-la-caja-2-del-piloto), [cómo funciona](arquitectura.md#actualizaciones)).
En la caja 2 corren el servicio, con el puente, y la caja:

- **Lo de la PC, fuera del programa:** el servicio lee la configuración de esa PC (el puente con eleventa) de
  `C:\ProgramData\PapeleriaPos\servicio.json`, que actualizar no toca. Manda sobre el `appsettings.json` del programa, y las
  variables de entorno (la clave de eleventa, que nunca va en un archivo) y la línea de órdenes mandan sobre ella.
- **El programa, en Archivos de programa:** `instalar-servicio.ps1` copia el servicio a `C:\Program Files\PapeleriaPos\Servicio`
  y lo registra desde ahí, como la caja, y pone `servicio.json` sin ajustes si no hay uno (nunca encima).
- **`actualizar.ps1`,** como administrador, desde el paquete nuevo (`actualizar.ps1`, `servicio\` y `caja\`; lo deja cada
  corrida del «Instalador de prueba»): dice qué versión hay y cuál pone, y no pone una anterior; pide cerrar la caja (los
  tickets en espera se guardan); detiene el servicio con calma; respalda la base y los dos programas (se guardan los últimos 3);
  cambia los programas, arranca el servicio y espera a que conteste con la versión nueva. Si no contesta, se detiene solo o la
  base sale dañada, regresa solo a la versión de antes, con su base. Antes de tocar nada se niega si el `appsettings.json`
  instalado trae ajustes propios (irían a `servicio.json`) o si la base ya tiene el aviso de dañada.
- **Lo prueba en Windows** el flujo nuevo «Instalación» de GitHub Actions, en cada PR que toca la instalación, el servicio o
  la caja: instala, pone una marca en la base y otra en `servicio.json`, actualiza con la caja abierta, se niega a poner una
  versión anterior, regresa sola de una que no arranca, pasa a Archivos de programa un servicio instalado como antes y al final
  quita todo, y revisa que la marca y `servicio.json` sigan en cada paso.
- **Decidido, por revisar** (en [la tabla](#decidido-mientras-el-dueño-no-estaba-2026-10-17)): la prueba con una persona real
  no lee `servicio.json`; la versión de los programas y dónde sale el paquete; qué pasa con los ajustes propios del
  `appsettings.json` de antes y con una base que ya tiene el aviso de dañada.
- **Falta:** usarlo en la caja 2 de verdad con el primer arreglo del piloto (con el servicio ya instalado ahí). Un límite
  conocido: si un día una migración tardara más de unos 30 s (una base muy grande), Windows daría por fallido el arranque y
  regresaría a la versión de antes ([detalle](arquitectura.md#actualizaciones)).

**Avance (2026-10-24): los mínimos de eleventa, las devoluciones parciales del puente y lo que salió al probar contra
una copia de la base de la tienda,** para igualar a eleventa ([paridad](paridad-eleventa.md#inventario)):

- **Los mínimos y máximos de eleventa.** En la base de la tienda (copia del 2026-10-24) están puestos en cerca de 4 de
  cada 10 productos activos, siempre iguales al máximo (1, 2, 5, 10, 50, 100…), y la mitad de esos ya está en su mínimo o
  debajo: la tienda usa «Productos bajos en inventario». Ahora la importación trae `DINVMINIMO` y `DINVMAXIMO` a cada
  variante, en su unidad (a granel, metros o piezas sueltas) y con la misma conversión que la existencia; 0 o vacío es sin mínimo.
  El mínimo igual al máximo se acepta: con eso o menos sale en «Bajos en inventario» y pide lo que falta para el máximo
  (en el mínimo justo, nada). En el piloto los pone la lectura de cada pocos minutos, también un cambio solo del mínimo
  (lee todo el catálogo y compara: eleventa no anota cuándo cambió un producto); la ficha (F3) los enseña sin dejarlos
  cambiar, con la nota de lo demás de eleventa, y el servicio lo rechaza. La importación final se los pone a los productos
  de eleventa que aquí no tengan ninguno ([migración](migracion-eleventa.md#qué-columna-de-eleventa-va-a-dónde)). Probado
  sin Firebird y contra el Firebird de prueba: la importación, la lectura (con 0, vacío, a granel y un cambio solo del
  mínimo) y la caja 2 del piloto.
- **Las devoluciones parciales del puente, sin el centavo de diferencia.** Desde el PR #132 la caja le da a cada devolución
  parcial lo acumulado redondeado menos lo ya devuelto, así varias de una línea suman su importe. El puente redondeaba
  cada parte por su lado en dos lugares: la vuelta (lo que se devuelve en eleventa de una venta de la caja 2: tres de tres
  sumaban aquí un centavo de más o de menos) y la ida de un ticket cobrado en eleventa (de tres plumas por $20.00, dos de
  una en una daban $13.34; juntas, $13.33). Los dos usan ya la regla de la caja (`CalculoDevolucion.ParteDe`, en el
  núcleo); la de un ticket de eleventa, con lo que de verdad ya salió (eleventa redondea a su modo), y la ventana pide
  autorizar justo eso. Las devoluciones de una venta de la caja 2 ya iban con los importes de la caja: lo que escribe el
  puente en eleventa (cada devolución y sus artículos, los movimientos del corte, lo devuelto del turno y del día, el
  ticket) es lo que salió de la caja 2, y la lectura no las vuelve a pasar. Probado contra el Firebird de prueba.
- **Lo que salió al probar `main` contra una copia de la base de la tienda** (cada arreglo con su prueba, con datos
  inventados; [migración](migracion-eleventa.md#qué-se-importa)):
  - **Las líneas viejas** (todas las de antes del 2024-10-05) no tienen `PRECIO_FINAL` ni `TOTAL_ARTICULO`: su precio
    está en `PRECIO_USADO`. Entraban en $0, con el costo en negativo, y la ventana de devoluciones las enseñaba en $0.
    Ahora la importación, la búsqueda en vivo de un ticket y el puente toman `PRECIO_USADO`. La importación final corrige
    lo que ya entró mal y lo cuenta aparte («Corregidos»: eleventa no los cambió), no como cambiado allá.
  - **El mayoreo, de ida:** lo cobrado en la caja 2 con una escala de mayoreo va a eleventa como el F11, con
    `USA_MAYOREO` en la línea y lo ahorrado en el `TOTAL_AHORRADO` del ticket. Antes iba como menudeo.
  - **El mayoreo, de vuelta:** un mayoreo nuevo o cambiado en eleventa de un producto que ya estaba no llegaba. Ahora su
    escala toma el precio nuevo (si sigue más barato que el menudeo y sin subir con la cantidad); sin escala, o si ya no
    cuadra, queda en «Mayoreo por revisar» con un aviso. Si eleventa se lo quita, se quita la escala.
  - **Las impresiones** (a granel con la medida pieza) entraban como kilo, con un aviso de KG que no era, y el ticket
    decía «0.2 kg». Ahora son «pieza a granel»: fracciones sin unidad. El aviso de KG queda para la medida KG. En la base
    de la caja 2, importada antes, la lectura corrige ese kilo una vez (en el piloto la unidad no se cambia aquí).
  - **Devolver todo lo que le queda a un ticket** dejaba en eleventa un ticket vendido en cero y sin artículos. Ahora va
    como su cancelación, como lo hace la tienda, y la ventana lo dice antes de confirmar.
  - **Los artículos comunes** eran cada uno un producto inactivo (127 en la base de la tienda), y se creaba un «Sin
    departamento» junto al «- Sin Departamento -» de eleventa. Ahora van todos a un producto, «Artículo común de
    eleventa», y lo que no tiene departamento, al de eleventa.
  - **Una existencia casi en cero** por el FLOAT de eleventa (−0.0000012) salía como negativa: se redondea como en la
    lectura.
  - **El puente con datos raros:** un producto sin descripción o sin departamento allá ya no lo detiene, y un código de
    más de 20 letras (lo que eleventa guarda en sus ventas) no se recorta: la venta queda por revisar, para anotarla a
    mano.
  - **Detalles:** el «Ticket N» ya no cuenta el ticket abierto de eleventa, y buscar sin acentos también quita la diéresis
    y el acento sueltos (¨ ´).
- **Después de la revisión del PR #139** (sin errores graves ni de dinero; cada arreglo con su prueba, y las de la revisión
  pasan):
  - **«Devolver todo» anotado a mano:** si no pasó sola y la tienda la anotó en eleventa como la cancelación del ticket (lo
    que habría escrito el puente), «Ya lo anoté en eleventa» ya deja elegir esa cancelación; ligada, la vuelta no la cuenta
    otra vez y la importación final no la deja por revisar.
  - **El mayoreo en la lectura:** bajar un rato el menudeo abajo del mayoreo ya no quita la escala del F11 (ni avisa que se
    lo quitaron): solo se quita si eleventa de verdad se lo quita (el precio de mayoreo igual al menudeo, o en cero). Subir
    el precio de un producto sin mayoreo ya no inventa un «Mayoreo por revisar» con el precio de antes, que eleventa deja
    ahí (casi dos de cada tres productos de la tienda). Y una promoción por cantidad de eleventa de la misma cantidad que
    la escala del F11 ya no se pierde al quitar el F11, ni al revés.
  - **El descuento en eleventa:** lo rebajado en la caja 2 (Ctrl+D, una promoción, el precio cambiado a la baja) va como
    lo deja eleventa: `PORCENTAJE_DESCUENTO` en el renglón y lo ahorrado en el `TOTAL_AHORRADO` del ticket (antes, solo
    lo del mayoreo y un porcentaje en cero).
  - **Los mínimos en la importación final, una sola vez:** con la primera importación que los trae; repetirla ya no
    regresa el mínimo que se quitó en F3.
  - **La medida KG también es pieza a granel** (decidido, por revisar): en la tienda está desactivada y no hay báscula;
    los productos a granel con KG (los que en el nombre dicen metro, a metro) ya no dicen «kg» en el
    ticket de la caja 2, y su unidad se decide en la depuración.
    En la base de la caja 2, la lectura los corrige una vez.
  - Probado también contra una copia nueva de la base de la tienda (borrada después): la lectura sobre una base importada
    antes corrige el kilo de los que lo traían y nada más; subir el precio de los productos sin mayoreo no deja nada por
    revisar, y bajar y regresar el menudeo de los que tienen escala del F11 la conserva.
- **Decidido, por revisar** (en [la tabla](#decidido-mientras-el-dueño-no-estaba-2026-10-17)): en el piloto, los mínimos de
  eleventa mandan; la importación final no pisa los que ya hay; lo que la ficha no aceptaría no se toma; lo devuelto en
  partes de un ticket de eleventa, con lo que de verdad ya salió; el mayoreo que cambia en eleventa; devolver todo lo que
  queda es cancelar allá, y su anotación a mano puede ser esa cancelación; la pieza a granel, también con la medida KG; un
  solo producto para los comunes; un código largo no se recorta; las líneas viejas corregidas; el descuento y lo ahorrado
  como en eleventa; los mínimos en la importación final, una sola vez.
- **Falta, en la tienda:** ver quién abre «Productos bajos en inventario» y qué hace con cuánto pedir; y, con la caja 2,
  que una venta con mayoreo o con descuento se vea en eleventa como las suyas (el ticket y sus reportes) y que devolver todo
  lo que quedaba deje el ticket cancelado allá.
- **El piloto alfa: los usuarios de eleventa (2026-10-25).** El dueño aprobó el piloto alfa y pidió traer los usuarios de
  eleventa (solo su número y su nombre, nunca su clave), con el PIN en el POS y cada operación anotada en eleventa a nombre de
  quien la hizo. Antes una base importada no tenía usuarios (nadie podía entrar ni dar de alta la PC) y todo iba a un solo
  cajero por PC. Hecho ([cómo](migracion-eleventa.md#los-usuarios-de-eleventa-y-a-nombre-de-quién-va-cada-cosa-el-piloto-alfa);
  [instalarlo](pruebas-en-tienda.md#instalar-la-caja-2-para-el-piloto)):
  - `importar-eleventa --duenio` trae a los activos de eleventa sin PIN y con los permisos por defecto, y al dueño con todos
    los permisos y el PIN que se pide ahí; sin él, una base sin dueño no se importa. Repetirla no duplica ni toca un PIN o unos
    permisos;
  - la lectura de cada pocos minutos trae a los nuevos, les cambia el nombre y da de baja a los que eleventa dio de baja, sin
    borrar ni regresar a nadie; los dados de alta aquí siguen igual;
  - en la entrada su ficha dice «sin PIN» y al tocarla «Todavía no tienes PIN: pídele al dueño que te lo ponga en
    Configuración › Usuarios y permisos.», con o sin la caja principal, sin sumar intentos; no se le nombra para autorizar ni
    para el corte. «Usuarios y permisos» dice quién no tiene PIN y de dónde viene, con «Ponerle PIN»;
  - `pin-usuario` pone o cambia un PIN desde la PC del servicio, con la regla de la pantalla;
  - el puente anota la venta (`CAJERO_ID` y su salida de inventario), la cancelación y la devolución (`DEVOLUCIONES.CAJERO`,
    con el usuario de eleventa, y su entrada al inventario) a nombre de quien la hizo, con el número de eleventa que tenía al
    ponerse en la bandeja; sin número, a nombre de `Eleventa:Cajero`, y lo dice el registro del servicio;
  - observar-eleventa ya no lee las claves de eleventa (leía la tabla de usuarios completa).
  - Revisado en una copia nueva de la base de la tienda (solo leyendo; se borró): eleventa nunca vende a nombre de otro en un
    turno abierto (un turno por cajero) y en sus devoluciones anota el usuario, no el nombre completo.
- **La revisión del PR #144 (2026-10-28):**
  - ligar por nombre a uno de aquí con uno de eleventa solo si no hay duda de que es la misma persona y no le cambia nada
    importante: activo, no es la primera cuenta, sin «Usuarios y permisos», sin número de eleventa, y el nombre de uno solo
    aquí y de uno solo allá. Antes se ligaba a uno dado de baja (con el PIN de quien se fue) o a la primera cuenta (lo del
    dueño iba a eleventa a nombre de otro, y la baja de ese otro lo daba de baja a él);
  - las bajas de la lectura se deciden al guardar, con el candado de escritura que usa «Usuarios y permisos», y contando a
    quien da los PIN en la sucursal de ese eleventa: la lectura y la pantalla al mismo tiempo ya no dejan a la tienda sin
    nadie que dé los PIN;
  - quien está de baja, o escribe un usuario sin PIN (el celular, dar de alta una caja, abierto en la red), oye lo mismo que
    con un usuario que no existe: así no se sabe quién es de la tienda. Su ficha en la caja sigue diciendo «sin PIN»;
  - observar-eleventa no lee, en ninguna tabla, lo que parece secreto (también la clave de la llave privada de facturación);
  - `pin-usuario` también desde el programa del servicio, que es lo que queda instalado en la caja 2;
  - `importar-eleventa --servidor`: la base de la caja 2 se arma desde la caja 2, leyendo por la red la copia del ensayo en
    la caja principal, nunca la base en uso;
  - si lo de la caja 2 quedó en el turno de eleventa de otro cajero, también lo dice la caja 2 (el chip «Eleventa»), y no
    solo el registro del servicio; y la base vuelve a tener el índice de la sucursal de cada usuario.
- **Decidido, por revisar** (en [la tabla](#decidido-mientras-el-dueño-no-estaba-2026-10-17)): la baja de eleventa llega
  sola y la vuelta no; cuándo se liga por nombre uno de aquí con uno de eleventa; `--duenio` en una base con dueño; lo
  de la caja 2 en un turno de eleventa de otro cajero; observar-eleventa sin las claves ni lo que parece secreto; lo que se
  dice al escribir un usuario de baja o sin PIN; `importar-eleventa --servidor` nunca con la base en uso; `pin-usuario` del
  servicio con una base que no está al día.
- **Falta, en la tienda:** que en eleventa cada venta de la caja 2 diga quién la cobró (el ticket y el reporte por cajero), y
  ver con qué usuario se abre eleventa en la caja 2 (el de quien vende); armar la base de la caja 2 desde la caja 2 con
  `importar-eleventa --servidor` contra la copia del ensayo (con el Firebird 2.0 de la tienda, protocolo 10).

**Avance (2026-10-25): el piloto alfa, juntar datos y los instructivos.** El dueño aprobó el piloto alfa «para recopilar
datos en un entorno real», con lo que ya hay, y agregar lo que junta datos sin cambiar lo que ve el cajero; el primer paso es
el ensayo contra una copia ([instructivos](pruebas-en-tienda.md#el-piloto-alfa-en-la-caja-2)):

- **El registro del servicio en archivos:** antes solo quedaban los avisos y los errores, en el Visor de eventos. Ahora, uno
  por día en `C:\ProgramData\PapeleriaPos\registros\servicio-AAAA-MM-DD.log` (en desarrollo, junto a la base), 30 días: lo del
  POS desde «Información» y lo de Microsoft desde «Aviso», escrito en un hilo aparte de a varias líneas (nada por escaneo), y
  sin secretos: la clave de eleventa, los tokens, los PIN y la contraseña de una cadena de conexión se tachan.
- **Lo que anotan el puente y la lectura:** cada intento de mandar algo a eleventa (qué, su número en la bandeja, si fue al
  cobrar o en la vuelta, lo que tardó y cómo quedó: con su folio, folio repetido, pendiente con su error o por revisar con su
  porqué), así la historia de los errores ya no se pierde cuando por fin entra; en cada cobro, lo que esperó el cajero y con
  qué folio salió el ticket (y por qué, si con el de la caja); cada lectura con lo que tardó, lo que cambió y sus avisos; el
  respaldo de eleventa del día (cuándo empezó, cuánto tardó, cuánto mide o por qué no se pudo); los turnos que se adoptan y
  los cortes que se toman; cuando el puente se detiene y se reanuda; y lo que sube de una caja que vendió sin conexión.
- **Lo que anota la caja** en su registro del día: cada venta (del primer artículo al cobro, cuántos renglones, cuánto tardó
  el cobro y cuánto de eso esperó a eleventa, con qué folio salió) y, cada hora y al terminar el turno, cuánto tardaron los
  escaneos (la mitad, el 95 %, el 99 % y el más lento, con cuántos fueron). Antes eso solo vivía en memoria.
- **`juntar-datos-piloto.ps1`** (en la caja 2, con cualquier cuenta): un .zip con los registros de los días del piloto, una
  copia de la base (la de ese momento, con «Respaldar ahora» y el PIN de quien puede; si no, el respaldo más reciente), en CSV
  la bandeja hacia eleventa y la bitácora (los saca el programa del servicio, `datos-del-piloto`, de esa copia, nunca de la
  base en uso), `servicio.json` y `caja.json` sin secretos, y un `LEEME.txt`. **`poner-clave-eleventa.ps1`** (como
  administrador): la clave de Firebird en la variable `Eleventa__Clave` del servicio, sin que se vea, y revisa que el servicio
  lea eleventa con ella; `-Quitar` la quita. Los dos van junto al servicio, en Archivos de programa.
- **El respaldo de eleventa del día va con su base** (`eleventa-AAAA-MM-DD.fbk.origen`): el de la copia del ensayo no cuenta
  como el de la real.
- **Los instructivos** en [pruebas en la tienda](pruebas-en-tienda.md#el-piloto-alfa-en-la-caja-2): instalar la caja 2, la
  clave, el ensayo contra una copia (sin tocar la base real), juntar los datos, regresar o terminar el piloto y restaurar un
  respaldo de eleventa.
- **Probado** con pruebas nuevas (sin Firebird y contra el Firebird de prueba) y en el flujo «Instalación» de Windows (los dos
  scripts con datos de mentiras; que nada de lo que se junta traiga la clave ni la llave de la caja).
- **Decidido, por revisar** (en [la tabla](#decidido-mientras-el-dueño-no-estaba-2026-10-17)): qué y cuánto se guarda en el
  registro, un renglón por intento y por lectura, cómo llega a la caja lo que esperó a eleventa, cuándo termina un turno para
  el resumen de los escaneos, la copia y los días que junta el script, dónde se hace la copia del ensayo y cómo se regresa, el
  respaldo de eleventa con su base, cómo se restaura un respaldo de eleventa y la clave solo en la variable del servicio.
- **Falta, en la tienda:** el ensayo mismo (un sábado o domingo), ver dónde queda el `gbak.exe` de Firebird 2.0 en la caja 2
  y si la caja 2 tiene WebView2; los scripts y lo de la ventana de Windows (el registro de la caja) solo se ven en Windows.

**Avance (2026-10-28): la revisión del PR #145.** No encontró nada que toque la base real de eleventa ni que deje ver la clave
si los instructivos se siguen tal cual; lo que sigue es para que aguante también un error de quien los sigue:

- **El regreso del ensayo deja el puente apagado, y lo revisa:** `Activo` y `Escribir` en `false` y, en Edge,
  `api/eleventa/envios` con `"activo": false` (lo de antes revisaba `origen`, que dice lo mismo escriba o no). Se regresa al
  respaldo de la caja 2 anotado al empezar (no al más reciente) y se ve la bandeja vacía antes que nada más. Escribir en la
  base real es [otra decisión del dueño](pruebas-en-tienda.md#empezar-a-escribir-en-la-base-real), con su respaldo y su
  regreso.
- **El .zip ya no lleva los PIN:** la copia de la base que va en él es otra, sin la huella del PIN de nadie (un PIN de 4 cifras
  salía de ella en segundos), ni la de la llave de cada caja, ni los códigos de Telegram; compactada y revisada antes de
  meterla. El respaldo de la caja 2 no se toca.
- **Los secretos se tachan por su nombre:** el valor de todo ajuste o variable del servicio cuyo nombre termina en clave,
  código, token, password, pass, PIN, llave o secreto (también `ControlPrint__Codigo`, del PR que sigue), en el registro del
  servicio, en el `servicio.json` del .zip y en la revisión del script; y un PIN o una contraseña con otro nombre
  («userpassword=», «pinNuevo»). Se tacha antes de recortar una línea larga.
- **El registro del servicio:** pasado el doble del tope del día ya no anota nada, ni los errores; lo que no se pudo escribir
  un momento (el archivo tomado) se reintenta en vez de perderse; y si el servicio truena al arrancar, la línea que dice por
  qué ya queda en el archivo.
- **El respaldo de eleventa sin su `.origen` no cuenta** para ninguna base: se vuelve a respaldar.
- **El ensayo:** la restauración con `-v` (no se cierra la ventana) y, si se corta, otro nombre en vez de borrar junto a la
  base real; la copia se queda en la caja principal; la base y `Escribir` en dos cambios con su revisión; «eleventa no
  contesta» con el puerto, sin quitar el Wi-Fi; el lector con el eleventa de la caja 2 cerrado unos minutos; y al final, en
  eleventa mismo, que a la base real no llegó nada (los tickets después del folio anotado).
- **El .zip nunca en OneDrive:** si el Escritorio se sube a OneDrive, va a `C:\ProgramData\PapeleriaPos\datos-del-piloto`.
- **Con la revisión del PR #144 y el lector por puerto (#142), juntados el 2026-10-29:** la base de la caja 2 se arma en la
  tienda, desde la caja 2, con `importar-eleventa --servidor` sobre la copia del ensayo: el instructivo hace primero la copia
  (en la instalación, con el turno de eleventa de la caja 2 abierto) y después la base, de esa copia; el ensayo usa la misma
  copia, el mismo día. Un PIN olvidado se pone con el programa del servicio (`pin-usuario`), que ya está en la caja 2. Los
  ajustes del lector por puerto se copian de eleventa a `caja.json` al instalar, y el lector se prueba en el ensayo con el
  eleventa de la caja 2 cerrado unos minutos.
- **Decidido, por revisar** (en [la tabla](#decidido-mientras-el-dueño-no-estaba-2026-10-17)): cómo se prueba «eleventa no
  contesta» en el ensayo, dónde va el .zip con OneDrive, y lo que cambió de las decisiones del 2026-10-25 (el registro, la
  copia del ensayo que se queda, el respaldo sin `.origen` y la copia de la base sin secretos).

**Avance (2026-10-29): la segunda revisión del PR #145, el instructivo del sábado.** No encontró nada ALTA: siguiendo el
instructivo tal cual, nada escribe en la base real. Lo que sigue es para que el dueño lo siga solo, en las PC de verdad:

- **El regreso del ensayo, en orden:** primero se apagan los dos con `Base` todavía en la copia, se revisa `"activo": false`, y
  solo entonces `Base` regresa a la real. Lo que el ensayo dejó en la bandeja (si no llegó a la copia) se queda: el paso 3 lo
  quita y nunca va a la real.
- **Los respaldos de eleventa, uno por día y por base, con su nombre:** `eleventa-AAAA-MM-DD-PDVDATA.fbk` y, el de la copia del
  ensayo, `…-PDVDATA-ENSAYO.fbk`. El de una copia ya no toma el lugar del de la real ni parece el de eleventa, y «Restaurar un
  respaldo de eleventa» dice cómo elegir uno de la base real (su `.origen`).
- **La base de cada respaldo se escribe y se compara en un solo lugar** (`ServidorEleventa.Identidad`): con un espacio al final de
  `Base` el respaldo cuenta (antes, gbak de toda la base una y otra vez sin escribir nunca), y uno que salió bien pero no cuenta
  espera 5 minutos y la caja dice por qué.
- **La base nueva de la caja 2 se pone con `restaurar.ps1`,** el que restaura un respaldo: espera a que el servicio suelte la base,
  aparta la vacía, revisa la copia y arranca el servicio; si algo falla, lo dice y deja la base como estaba. No acepta una base
  con su `-wal` al lado.
- **El paso 5 del ensayo, con las herramientas** (`observar-eleventa`), sin el repositorio; el paquete en `C:\PapeleriaPos-paquete`
  (nunca la carpeta de la cuenta), los bloques del `gbak` con lo que pregunta al final, esperar a la primera lectura, de dónde sale
  `Cajero` (la importación dice el número del dueño), qué se borra al terminar y que el paquete y las herramientas salen del mismo
  commit.
- **Una clave corta (de menos de 8) se tacha solo suelta:** una de 4 cifras ya no destroza los folios ni los milisegundos que la
  contienen, en el registro ni en el .zip.
- **Decidido, por revisar** (en [la tabla](#decidido-mientras-el-dueño-no-estaba-2026-10-17)): los nombres de los respaldos de
  eleventa, cómo se pone la base nueva, la clave corta, `Cajero` y la carpeta del paquete.

#### Al terminar el piloto

> **Desde el 2026-11-28 no hay día D** (dueño): eleventa se deja poco a poco, el POS puede pasar a mandar en el catálogo en
> cualquier momento, y ni el conteo físico de todo ni la «importación final» son pasos con fecha
> ([catálogo único](propuestas/central-catalogo-unico.md#5-las-existencias-no-necesitan-día-d)). Lo de abajo que supone un
> corte (el 3) queda como historia; lo demás sigue.

Cada parte entra sin detener a la caja 2:

1. **Terminar la venta** (lo que falta de la entrega 3) y **la base visual** (entrega 2), con lo que enseñen el piloto y
   las búsquedas guardadas.
2. **Los permisos por usuario** (entrega 1) y **la entrada y el corte** (entrega 6) ya están, desde el 2026-10-15 y el
   2026-10-14 ([avance](#primero-la-versión-unicaja-entrega-0)).
3. **Dejar eleventa:** el servicio nuevo en la caja principal y la caja 2 conectada a él, con su rendimiento (entrega 5:
   escaneo contra la copia local, cambios avisados, plazos y estados de la red); la red de la tienda arreglada; la
   impresora de tickets compartida con reintento; el día pico con el simulador; los reportes de ventas (entrega 9), que
   el dueño usa hoy en eleventa (la parte 1 ya está, 2026-10-22); la depuración del catálogo y el conteo físico.
   Eleventa queda de consulta ([lo que falta, en orden](paridad-eleventa.md#2-para-dejar-eleventa)).
4. **El resto del rediseño:** la configuración (7), las pantallas de atrás (8) y lo que se señala (13).
5. **Lo que eleventa no tiene:** el módulo de impresión con las tres impresoras de inyección y la bandeja (entrega 4),
   que retira Control Print; servicios con costo real y pedidos (fase 4); la ganancia real del mes; WhatsApp
   (entrega 11); el ticket desde el celular (entrega 12, fase 8). El bot de Telegram de verdad, cuando se quiera: es
   chico.

### Para el piloto con dos cajas

Lo que falta para tener en la matriz lo que hoy hace eleventa, con la caja principal y la secundaria, más lo ya
planeado. Revisado el 2026-10-08 contra el plan, el código y los PR abiertos. **El orden ahora lo da
[la versión unicaja y el piloto en la caja 2](#la-versión-unicaja-y-el-piloto-en-la-caja-2) (2026-10-10):** esta tabla
queda como la lista completa.

**Las pruebas en la tienda solo se pueden sábado y domingo:** entre semana se programa, se simula y se deja todo listo
para esos días ([forma de trabajar](notas.md#forma-de-trabajar), [guía de los fines de semana](pruebas-en-tienda.md)).

| Qué | Dónde está | Estado |
|---|---|---|
| **La red de la tienda:** diagnóstico en la próxima caída real (desconectar el módem no la reproduce), con el script de diagnóstico en las dos cajas, y el arreglo, por aprobar, con lo que ya hay: el módem solo al internet del Tenda, red local nueva, IP fijas puestas en cada equipo, los equipos de la tienda en el switch que ya hay y no en el Tenda, e impresoras por IP sin WSD | [Red de la matriz](arquitectura.md#la-red-de-la-matriz), [notas](notas.md#red-de-la-tienda) | Falta: el script (chico) y dos fines de semana ([guía](pruebas-en-tienda.md)) |
| En el POS, por la red: que la caja 2 vuelva a buscar sola a la principal, avisos de lo configurado por nombre o con WSD, la franja «sin internet» o «sin red local» y la bitácora de red | [Red de la matriz](arquitectura.md#la-red-de-la-matriz) | En código (2026-10-17, [avance](#la-versión-unicaja-y-el-piloto-en-la-caja-2)): falta verlo en Windows y en la tienda |
| **Las tres impresoras de inyección** (dos WF-6590 y una L5590): cada una con sus costos, su cola en cada PC, su contador, su calibración y sus hojas por cobrar | [Impresión](impresion.md#varias-impresoras), [notas](notas.md#impresoras) | En código (2026-11-03, rama `impresiones/varias-impresoras`); falta leer la L5590 por SNMP y medir su spool en la tienda |
| **La impresora de tickets compartida:** reintento si las dos cajas imprimen a la vez y botón «Reintentar». No hay cajón | [Notas](notas.md#impresoras) | En código (entrega 5, parte 3, 2026-10-16): la cola de cada caja; falta probarla en la tienda con las dos cajas |
| **Reportes de ventas:** día contra hace un año (el mismo día de la semana; decidido el 2026-10-22, por revisar), mes y año a la fecha contra el año anterior, meses cerrados; venta neta, tickets, ticket promedio, costo, utilidad y margen; por departamento, caja, cajero y forma de pago; exportar a Excel y líneas en el resumen de Telegram; la utilidad solo la ve el dueño. El año anterior sale del historial de eleventa (su utilidad, con el costo capturado en eleventa) | [Notas](notas.md#reportes) | Se adelantaron (2026-10-22). La entrega 9 ya está en código, sus dos partes ([avance](#primero-la-versión-unicaja-entrega-0)), con Excel y «Ventas por período»: falta verla en Windows. Las líneas en el resumen de Telegram esperan a que se retome Telegram |
| **Ganancia real del mes:** el reporte (gastos fijos, consumibles del mes, recibo de luz, equipo con su depreciación y comisión de la tarjeta; utilidad bruta − mermas y faltantes − gastos = ganancia; punto de equilibrio y cierre del mes por Telegram). La captura de cada gasto cuando se paga no se pospone: propuesta, por aprobar, hacerla con la entrega 3 de la fase 3 (consumibles del mes), para todos los gastos | [Administración](#administración-y-punto-de-equilibrio), [servicios](servicios.md#tres-niveles-de-costo) | El reporte, pospuesto: después de la prueba con una persona real y su aprobación (2026-10-09) |
| Fusionar a `main`, en orden, los PR abiertos (#27 en adelante) | `main` llega hasta la entrega 2 de la fase 3 | Hecho el 2026-10-10: del #27 al #52, con el #45. En Windows pasan todas las pruebas |
| Probar en Windows con las dos cajas reales: servicio, alta de la caja 2, contingencia, respaldos, ventana de la caja y ticket desde las dos (el cajón, cuando lo haya) | Fase 1, entregas 1 y 3 | Falta: un sábado o domingo, sin tocar los datos de eleventa ([guía](pruebas-en-tienda.md#después-al-dejar-eleventa-las-dos-cajas-con-el-pos)) |
| Crear el bot de Telegram de verdad y probarlo | Fase 1, entrega 4 | Falta |
| Probar la impresión con la cola de laboratorio y después con la real | Fase 1, entrega 5 | Falta |
| Prueba con una persona real | [Ver arriba](#prueba-con-una-persona-real) | La primera fue el 2026-10-10, con la pantalla de hoy, y fue precaria (por eso el rediseño). La siguiente es el fin de semana del 17 y 18 de octubre, con la pantalla nueva lista; de su aprobación dependían los reportes, que se adelantaron el 2026-10-22 |
| Medir un día pico (~120 tickets) con las dos cajas, en la caja principal real | El simulador de cajas (`simular-cajas`, [avance abajo](#para-el-piloto-con-dos-cajas)) y la [guía](pruebas-en-tienda.md#el-día-pico-en-la-caja-principal-real) | El simulador ya está (2026-10-17) y se midió en la PC de desarrollo; falta un fin de semana en la caja principal |
| Precios y clientes | [Fase 3](fase-3-precios-clientes.md) | Las entregas 1 y 2 ya están en `main`. Propuesta, por aprobar: que la entrega 3 (consumibles del mes) capture todos los gastos del mes cuando se pagan; el reporte de la ganancia va con los reportes |
| Servicios con costo real (engargolado y enmicado con depreciación, luz y consumibles; impresiones por impresora), pedidos y WhatsApp desde la PC. Apartados y cotizaciones guardadas quedan como mejora: el eleventa de la tienda no los tiene | Fase 4 ([servicios](servicios.md), [pedidos](pedidos.md), [WhatsApp](whatsapp.md)) | Falta su plan |
| Instalador de la tienda, soporte a distancia (NetBird gratis u otro) y cómo se actualiza | [Por definir](#pendientes) | Falta |
| Respaldo cifrado fuera de la tienda y vigilancia de la caja principal: se reporta a Healthchecks.io cada pocos minutos en horario, y si no abre o se apaga, Healthchecks.io avisa por Telegram (el bot del POS no puede avisar de su propia caja) | Fase 5 ([notas](notas.md#respaldo-fuera-de-la-tienda-y-aviso-de-apertura)) | Falta (chico). **No existe todavía:** los respaldos del POS están en el mismo disco que su base (auditoría 2, A12-04, 2026-12-03) |
| Depuración, conteo físico, importación final y arranque | Fase 5 y [depuración](#depuración-del-inventario) | Falta. **Sin día D** (dueño, 2026-11-28): la depuración y los conteos van por partes, y la importación final queda como herramienta que se puede correr las veces que haga falta ([catálogo único](propuestas/central-catalogo-unico.md#5-las-existencias-no-necesitan-día-d)) |
| Promociones y kits, si el piloto queda cerca del regreso a clases | [Fase 3](fase-3-precios-clientes.md) | Las promociones con fechas ya están (2026-10-22, [avance](#primero-la-versión-unicaja-entrega-0)); en el piloto no se aplican. Los kits siguen pospuestos: la tienda no los usa |

**Avance (2026-10-17): el simulador de cajas y el día pico en la PC de desarrollo.** Lo que pedían la fila del día pico
y la [prueba de las sucursales](prueba-sucursales-linux.md#lo-que-hay-que-arreglar-o-construir): un día pico con varias
cajas contra el servicio de verdad, como le hablan las cajas, también con la red caída. Es `simular-cajas`, en
Herramientas ([cómo se corre](../README.md#el-día-pico-con-varias-cajas-simulador); en la tienda,
`scripts\simular-dia-pico.cmd` con [su guía](pruebas-en-tienda.md#el-día-pico-en-la-caja-principal-real)). Es una
herramienta de prueba: no cambia nada del POS, y no corre contra un servicio que no sea de prueba ni contra uno en el
piloto con eleventa.
- **Las cajas son las de verdad, sin la pantalla:** cada caja simulada usa las clases de la caja (`ClienteCaja`; la
  contingencia con su latido, su aviso y su copia al día; su `caja-local.db` en una carpeta temporal; la foto del
  catálogo para escanear y buscar; sus dos conexiones y sus plazos) y le habla al servicio por HTTP, con la llave de su
  caja. Las da de alta con el PIN del dueño (o usa las que ya había), entra quien atiende y abre su turno.
- **El día:** tickets de 1 a 8 renglones de lo más vendido, con su cantidad; algunos buscados por nombre (letra por
  letra, contra la copia) y los rápidos; efectivo con billetes, tarjeta, transferencia y mixto; una entrada y dos salidas
  de efectivo por caja; cancelaciones (con el PIN del encargado) y devoluciones, también de tickets de la otra caja. Al
  40 % del día el dueño cambia el precio de lo más vendido mientras una caja lo tiene en el ticket (la caja principal
  rechaza ese cobro y se cobra otra vez con el precio nuevo); al 60 % llega un producto que nadie había dado de alta: la
  caja 1 lo da de alta ahí mismo y lo vende, y después la otra lo escanea con lo que le llegó a su copia. Al final, el
  corte Z de cada turno, contando lo que espera el corte. Las horas siguen las de la tienda, de 9:00 a 20:30 (más gente
  a mediodía y a la salida de la escuela), comprimidas en los minutos que se pidan; con la misma base sale el mismo día.
- **La caída** (`--caida 30s@50%`): corta la red de la caja 2 (la del Wi-Fi) como un interruptor: no conecta, y lo que
  iba a medias, también el aviso, se corta. La caja cobra con su copia, lo deja en su bandeja y lo sube al volver.
- **Qué mide:** lo que espera quien atiende (escanear, buscar, cobrar en línea y sin conexión), el latido, cuánto tarda un
  precio en llegar a la copia de cada caja, cuánto tarda en subir la bandeja al volver la red, abrir la caja y cada
  llamada a la caja principal por su ruta (la mitad, 19 de cada 20, el 99 %, la peor y cuánto pesa); y la memoria y el
  procesador del servicio. Lo compara con las [metas de la propuesta](propuesta-interfaz.md#metas) y las de
  [la prueba de las sucursales](prueba-sucursales-linux.md#qué-se-mide-y-cuándo-sale-bien).
- **El cuadre, al final:** cada venta que cobró cada caja está una sola vez en la caja principal, con su folio y su total,
  y no hay ninguna de más; los folios de cada caja, seguidos; lo hecho sin conexión subió una vez y la bandeja quedó
  vacía; el turno y el corte de cada caja (ventas, canceladas, tarjeta, transferencia y lo contado contra lo esperado) y
  el corte del día; las existencias bajaron lo vendido menos lo devuelto y son la suma de su kardex, en toda la base;
  ningún folio repetido; la copia de cada caja quedó al día. Si algo no cuadra, el informe dice qué y cuánto, y el
  comando sale con 1. La prueba automática (`SimuladorCajasTests`) corre 2 cajas × 10 tickets con la caída y revisa el
  cuadre, no los tiempos.
- **Medido en la PC de desarrollo** (i9-13900HX con Linux; el servicio en Release con una copia de la base ficticia de un
  año, 1,458 productos, y en la última columna con el catálogo copiado 4 veces, 5,832, como el de la tienda; 2 cajas ×
  120 tickets en 10 minutos; la PC no estaba sola, pudo tener compilaciones y pruebas de otras ramas a la par). Sin la
  pantalla: lo que tarda en pintarse se mide en la caja de Windows. 19 de cada 20 veces y, entre paréntesis, la peor:

  | Qué | Meta | Sin caída | Con la caída de 30 s | Catálogo ×4, con la caída |
  |---|---|---|---|---|
  | Escanear → la línea (contra la copia) | La mitad ≤ 16 ms, el 99 % < 50 ms | 0.06 ms (3.3 ms) | 0.07 ms (1.9 ms) | 0.06 ms (1.7 ms) |
  | Escribir → resultados (contra la copia) | < 100 ms | 0.97 ms (26 ms) | 0.95 ms (33 ms) | 1.5 ms (28 ms) |
  | Cobrar → listo, en línea | < 300 ms | 31 ms (404 ms¹) | 25 ms (412 ms¹) | 24 ms (268 ms¹) |
  | Cobrar → listo, sin conexión | < 300 ms | No se dio | 16 ms (2 cobros) | 82 ms¹ (2 cobros) |
  | El latido | < 100 ms | 1.3 ms (20 ms) | 2.6 ms (29 ms) | 1.3 ms (20 ms) |
  | Un precio → en la copia de cada caja | < 2 min | 0.2 s | 0.25 s | 0.63 s |
  | Volver la red → la bandeja arriba, en línea | < 2 min | No se dio | 3.5 s | 2.6 s |
  | Abrir la caja (bajar la copia completa y armar su foto) | < 5 s | 0.85 s | 1.1 s | 2.0 s |
  | Memoria del servicio: antes del día → al terminar | < 300 MB | 261 → 370 MB | 262 → 383 MB | 282 → 422 MB |

  ¹ La primera del día: lo que se usa por primera vez se compila (en el servicio recién arrancado o en la caja). El 99 %
  del cobro en línea: 84, 33 y 90 ms.
- **Cuadró en todas** (también en las de abajo): las 240 ventas, ninguna perdida ni duplicada; los folios del 1 al 120 en
  cada caja; lo cobrado sin conexión, arriba una sola vez; cada corte sin diferencia entre lo esperado y lo contado; el
  corte del día con sus 236 tickets; las existencias de los ~300 productos que se movieron bajaron lo vendido menos lo
  devuelto, y en toda la base cada existencia es la suma de su kardex. El servicio usó el 2 % de un núcleo.
- **Con la caída de 2 minutos a mediodía** (`--caida 2m@25%`, cuando hay más gente): la caja 2 trabajó sin conexión
  0.8 s después de caerse y cobró 30 tickets con su copia (19 de cada 20 en 21 ms). 6.9 s después de volver la red ya
  había subido sus 33 cosas (30 ventas, un movimiento de efectivo y dos de la bitácora), cada una una vez, y trabajaba en
  línea; las devoluciones que esperaban a la caja principal se hicieron al volver. El precio que el dueño cambió durante
  la caída le llegó en cuanto volvió (33 s después del cambio). Cuadró igual.
- **Lo que no cumple: la memoria del servicio.** La meta es menos de 300 MB y sin crecer de un día a otro (antes de la
  entrega 5 usaba ~190–230 MB en esta PC). Ahora empieza el día con 250–280 MB y lo termina con 370–420 MB (lo más, con
  el catálogo ×4). No es una fuga: con 1,200 tickets sin esperas llega a ~410 MB y de ahí no pasa, sube y baja con cada
  recolección. Lo que ocupa, según Linux: 120–226 MB la memoria propia del servicio (sobre todo los objetos de .NET),
  90–107 MB lo que .NET arma para el código que compila al vuelo y 67–79 MB sus bibliotecas. Con el recolector de
  memoria «de estación» en vez del «de servidor», el mismo día con la caída queda en 230 → 307 MB, con el cobro igual 19
  de cada 20 veces (27 ms) y más lento el 99 % (97 ms contra 33); compilado de antemano (ReadyToRun) no baja, y con 2
  núcleos tampoco. No se cambió: ni así llega a la meta, y tiene su costo. Primero se mide en la caja principal con el
  simulador, que lo dice; si allá pasa de 300 MB, lo primero es probar el recolector de estación, o revisar la meta, que
  se midió antes del catálogo en memoria y la búsqueda de la entrega 5.
- **Otras cosas que se vieron, sin meta propia:** lo que cambió pesa en promedio 0.6 KB por pedido (unos 470 en el día,
  entre las dos cajas); la copia completa, 1.1 MB (4.1 MB con el catálogo ×4), y bajarla con el día en marcha, 0.5–1.1
  s; de lo demás, lo más lento es el conteo cíclico del día al entrar a vender, ~200 ms. Con el catálogo ×4, un precio
  tarda más en llegar a la copia (0.6 s) porque la caja vuelve a armar el índice de su búsqueda, de fondo. La medición
  de la copia (`MedicionCopiaTests`) pedía lo que cambió sin decir qué versión de lo más vendido traía la caja, y cada
  «un precio» llegaba con lo más vendido completo (62 KB con el catálogo ×4); ya lo pide como la caja: 1.9 KB.
- **Falta:** correrlo en la caja principal real un sábado o domingo
  ([guía](pruebas-en-tienda.md#el-día-pico-en-la-caja-principal-real)), y si da tiempo con la caja 2 por su Wi-Fi; y
  para la prueba de las sucursales, la carga sostenida (varios días seguidos, para ver la memoria de un día a otro) y
  apagar el servicio a media venta, que el simulador no hace.

**Respuestas del dueño (2026-10-08):** usa el reporte de ventas por periodo (día, mes y año a la fecha) y la comparación
contra hace un año, y se agregarán más; la meta es saber exactamente cuánto se gana. Las recargas y el pago de servicios
quedan pospuestos. No hay nada fiscal. Su eleventa no tiene apartados ni cotizaciones. Todas las impresoras van por la
red local.

**Respuestas del dueño (2026-10-09):** los reportes se retoman después de la prueba con una persona real y su
aprobación; no quiere lista de compras: el arreglo de la red se hace con lo que ya hay; la utilidad y la ganancia solo
las ve el dueño. Los gastos son renta, luz, insumos y sueldos, y todo lo que se gaste se captura en el momento. No hay
contador por ahora (está en los planes). El equipo no tiene fecha de compra. No hay cajón. Todo va por cable salvo la
caja 2, que va por Wi-Fi. El problema de la red es anterior al Tenda: el módem solo ya perdía la red local, y se cambió
el módem sin que se arreglara. En esas caídas esperaban a que volviera el internet y, para seguir trabajando, usaban los
datos del celular y conectaban la impresora directo a la PC con un cable de red. Se cae toda la red local, casi siempre
que se va el internet, y solo en una caída real: si se desconecta el módem o el cable de internet, no se reproduce.
Durante la falla no contesta el ping y los celulares no se conectan al Wi-Fi. Cuando pasa, la red se cae en cuanto se va
el internet y vuelve en cuanto regresa. El Tenda está bien configurado y conectado a su switch. En el último medio año
se fue el internet 3 veces, y suele tardar unas 12 horas en volver. No hay ningún no-break.

**Respuestas del dueño (2026-10-21):** la semana del 12 estuvo en una caída: desconectó el cable de red que va del módem
al Tenda, lo volvió a conectar después de un rato, con el internet todavía caído (volvió hasta el día siguiente), y la
red local no volvió a caerse; no es concluyente y es poco probable poder hacer más pruebas
([notas](notas.md#red-de-la-tienda)). Para seguir trabajando, la caja 2 tomó internet del Wi-Fi de un celular y la caja
principal de otro celular por cable USB, sin dejar su cable de red: por eso es indispensable que la caja 2 tenga su
propia copia (ya la tiene, entrega 5). Pidió analizar un solo celular para las dos; la caja principal no tiene Wi-Fi
([análisis](arquitectura.md#la-red-de-la-matriz), por probar en la tienda). La sucursal 2 empezará con una sola PC, así
que no tendrá la sincronización entre cajas de la matriz.

### Varias sucursales (pospuesto)

El 2026-10-08 el dueño pospuso la multisucursal para completar primero el POS de una sucursal. El **2026-11-26** se
acotó la 1.ª fase del modo servidor y se eligió su infraestructura ([central](servidor-remoto.md)):

- **Infraestructura elegida:** **Oracle Cloud Always Free en modo Pay-As-You-Go (PAYG)** (Querétaro, ARM64) a **$0/mes**
  ([central](servidor-remoto.md), [notas](notas.md#para-retomar-la-multisucursal)), respaldada con Litestream en
  Backblaze B2. La [prueba](prueba-sucursales-linux.md) en la laptop o PC del dueño sirve para ensayar antes de contratar/subir.
- **Qué entra en la 1.ª fase:** sincronización entre sucursales, catálogo maestro, precios por sucursal, flujo de
  mercancía/traspasos y el panel del dueño.
- **Qué queda fuera:** la **videovigilancia** sale definitivamente del alcance del servidor ([cámaras](camaras.md)); el
  **bot de Telegram** pasa a evaluación y comparativa ([evaluación](evaluacion-telegram.md)) y, junto con **WhatsApp** y
  la **integración IoT**, no entra en la 1.ª fase del servidor. La ausencia del dueño se gestionará mediante **permisos
  locales** (encargado con suficiente poder de decisión).
- **Lo investigado** y lo que sí aplica ya con una sucursal está en [notas](notas.md); las ideas, en
  [ideas](ideas.md#varias-sucursales-pospuesto).
- **El modelo de datos** ya lleva la sucursal en todo registro. Lo que hoy da por hecho una sola sucursal está en
  [notas](notas.md#para-retomar-la-multisucursal) para arreglarlo al retomarla; lo nuevo (fase 4) no debe sumar más
  supuestos de ese tipo.
- **Cuándo retomarla:** cuando el dueño decida pasar la sucursal 2 (o la 3.ª) al POS, unos 6 meses antes de esa fecha;
  mientras, la sucursal 2 abre con eleventa ([señales](notas.md#para-retomar-la-multisucursal)).

### 2026-11-28: quitar fondo, entrega 2 (medidas, copias y la F en juntar)

Sigue a la entrega 1 (panel de herramientas y quitar fondo; propuesta en `docs/propuestas/quitar-fondo.md`, en otro PR). En la ventanita:
- **Tamaño** (`Alt+M`): «Foto entera» o una medida. Con medida, el recorte sale centrado en la cara. La cabeza se encuentra con la misma máscara de la persona: se ensancha, se angosta en el cuello y se vuelve a ensanchar en los hombros. Las flechas mueven el recorte, `Alt+↑`/`↓` lo agrandan o achican, e `Inicio` lo regresa a donde estaba.
- **El recorte nunca se sale de abajo ni de los lados.** Solo de arriba, si la cabeza está pegada al borde, y ese aire se rellena con el fondo. Avisa si a esa medida se verá borrosa (menos de 150 ppp).
- **«Editar medidas…»:** nombre, ancho y alto, todo con teclado. Para quitar una medida se borra su nombre.
- **Copias** (`Alt+C`): van acomodadas en la hoja con líneas de corte, y la ventanita dice cuántas caben por renglón.
- **En la ventanita de juntar, `F`** sobre una miniatura le quita el fondo a esa imagen, con el último fondo que se usó. Otra `F` lo regresa.

**Decidido, por revisar con el dueño:**
- Las medidas de fábrica: Infantil 2.5 × 3 cm y Credencial 3.5 × 4.5 cm. Él las cambia con «Editar medidas…».
- En el recorte, la cabeza ocupa el 58 % del alto, con un 10 % de aire arriba.
- La foto entera va a 9 cm de alto.
- `Shift+F` dentro de juntar (abrir la ventanita de quitar fondo con una sola imagen) queda para después.

### 2026-11-29: recorte automático de capturas (estudio)

El dueño pidió estudiar el recorte automático de capturas de pantalla de los clientes, y cómo corregirlo sin estorbar el flujo
en Word. La propuesta: detectar las capturas por su proporción y quitar las barras y el fondo alrededor. El recorte va con
`\piccrop*` del RTF, que guarda la imagen completa: si sale mal, se corrige en Word con Recortar o Restablecer imagen, sin
regresar al POS. Por pedido del dueño es una herramienta propia, «Capturas» (C en el panel), porque quien manda capturas manda solo capturas. Es juntar con el recorte puesto, y `X` quita o pone el recorte de una.
El prototipo acierta con capturas sintéticas. Falta probar en el Word de la caja y con capturas reales.
[Propuesta](propuestas/recorte-de-capturas.md), por decidir.

### 2026-11-29: quitar fondo, orilla más precisa y tira de fotos

El dueño probó la herramienta con una foto real: va por buen camino, pero el pelo salía borroso y con un halo claro. Además pidió la **tira de fotos**: las fotos de la medida, una al lado de la otra en Word, 6 de entrada y que se pueda cambiar en el momento.
- **La orilla se afina con los colores de la foto** (`OrillaFina`). En la orilla que el modelo deja a medias, cada píxel se compara con el color de la persona cerca y con el de la pared cerca: un mechón oscuro sobre pared clara queda de persona, y la pared entre mechones queda de fondo.
  - Donde persona y pared se parecen de color, o la pared tiene textura (granito, ladrillo), se deja lo del modelo.
  - Lo que el modelo da por persona segura no se agujera, y lo que da por fondo seguro no se vuelve persona.
  - Trabaja a lo más a 1200 px y solo en el rectángulo de la orilla: unos 130 MB más y medio segundo más.
- **Probado y descartado:**
  - **BiRefNet lite** deja la orilla más limpia, pero usó casi 13 GB de memoria y 5 a 7 s por foto en la PC de desarrollo. No cabe en las cajas.
  - **MODNet a 768 y 1024 px** toma pedazos de pared por persona.
  - **Un filtro guiado** casi no cambiaba la máscara.
- **La tira:**
  - Con una medida empieza en 6 fotos; la foto entera, en 1.
  - Se cambia en la ventanita con `Alt+C` y no se recuerda: la siguiente foto vuelve a empezar en 6.
  - Las fotos van pegadas, sin separación y con su línea de corte. Así caben las 6 infantiles en un renglón de carta con los márgenes de Word. Si no caben, la ventanita dice en cuántos renglones van.

## Decidido mientras el dueño no estaba (2026-10-17)

El dueño (2026-10-17): «te quedarás un buen rato trabajando solo; si tienes preguntas, haz una sugerencia recomendada y
apruébala; cuando vuelva reviso todo». Esto se decidió así, con la opción recomendada, y queda **por revisar**:

| Pregunta | Decisión | Dónde |
|---|---|---|
| Si un ticket no salió y el cliente ya se fue, ¿solo «Reintentar»? | También «No imprimirlo»: la cola sigue y el ticket se reimprime después desde las ventas del día. Además evita un ticket doble cuando la impresora imprimió pero no lo confirmó | #108 |
| Después de una restauración de eleventa, lo que se perdió de la caja 2, ¿a mano o se vuelve a mandar solo? | A mano en eleventa: queda listado como por revisar. Mandarlo solo le daría folios nuevos, distintos a los impresos, quizá en turnos que allá ya no existen | Puente, parte 3 |
| Si en la caja 2 no hay `gbak.exe`, ¿se copia o se escribe sin el respaldo propio? | Se copia el de Firebird 2.0 de la caja principal, con su `fbclient.dll` (se ve en la tienda; [guía](pruebas-en-tienda.md)). El respaldo sigue siendo obligatorio para escribir | Puente, parte 3 |
| La entrega 9 (reportes) | Justo después de aprobar la prueba con una persona real, empezando por lo que hace el reporte de ventas de eleventa y la comparación contra el año anterior ([paridad](paridad-eleventa.md#recomendaciones)) | Entrega 9 |
| ¿La entrega 9 espera a la prueba con una persona real? | Se adelanta la entrega 9 (2026-10-22): lo demás de la paridad ya está y el dueño pidió no detenerse hasta igualar a eleventa | Entrega 9, parte 1 |
| Con qué se comparan los reportes («¿contra el mismo día de la semana del año pasado o contra la misma fecha?») | Hoy y la semana, con 52 semanas antes (el mismo día de la semana); el mes y el año, con las mismas fechas. La semana va de lunes a domingo. Lo que incluye hoy, hasta el mismo momento del día que le toca (un 29 de febrero, hasta el final del 28); un periodo que ya pasó, completo. En la gráfica de un febrero de 28 días, el 29 del año pasado va en el 28 (revisión del PR #131) | Entrega 9, parte 1 |
| Los reportes en el piloto con eleventa | Solo lo que vendió la caja 2, sin el historial de eleventa (es de toda la tienda) y sin comparar contra el año pasado; la pantalla lo dice. Es el piloto con la lectura o con el envío a eleventa (`Eleventa:Activo` o `Eleventa:Escribir`): la lectura es lo que marca el piloto en la trastienda y en las promociones, y una caja 2 que solo lee el catálogo también tiene solo lo suyo (revisión del PR #131) | Entrega 9, parte 1 |
| Los detalles de los reportes | La venta neta y la utilidad, como el corte del día; el ticket promedio, la venta neta entre los tickets; un ticket cancelado no cuenta en el periodo en que se cobró, y las cancelaciones que se cuentan son las hechas en el periodo, como en el corte del día (revisión del PR #131); lo devuelto se resta del cajero del ticket y de la forma en que se regresó (el efectivo, sin el redondeo al peso); las diferencias de corte, las de los cortes hechos en el periodo; lo que más se vende, por lo vendido, sin las impresiones ni el artículo común, y lo juntado en el producto en que quedó; los botones de arriba llevan al periodo de hoy y ← → a los anteriores, completos; sin índices nuevos | Entrega 9, parte 1 |
| El historial de eleventa en los reportes (revisión del PR #131) | Su artículo común, como el de aquí: aparte y sin utilidad (la importación lo marca; lo ya importado, al migrar). Lo que el total de un ticket tiene de más o de menos contra sus artículos, «Sin desglose» (la importación lo avisa), así las ventas por departamento suman la venta neta. Lo devuelto cuenta el día de la venta, como lo guarda eleventa: un mes cerrado puede diferir un poco del reporte de eleventa | Entrega 9, parte 1 |
| Las impresiones que se vendieron en eleventa (revisión del PR #131) | Se quedan en el departamento de su producto: en eleventa son productos a granel con el nombre y el departamento que les puso la tienda (no se reconocen con seguridad), y aquí se venden igual (los rápidos) hasta que el módulo de impresión cobre en la matriz (entrega 4); así se comparan con lo mismo. El renglón «Impresiones» es lo que cobra el módulo de impresión | Entrega 9, parte 1 |
| Una cancelación en eleventa de un ticket de la caja 2 que ya tenía devoluciones (revisión del PR #131) | Aquí es la devolución de lo que quedaba (eleventa cancela lo que quedó; aquí no se cancela un ticket con devoluciones) y la venta sigue cobrada: cancelarla restaba dos veces lo ya devuelto en el corte del día y en los reportes. En la bitácora queda como la cancelación que fue | Puente |
| Lo vendido en el corte del día (revisión del PR #131) | Lo cobrado ese día en la sucursal, por la hora en que se cobró, como los reportes y el resumen del día: una venta sin conexión que sube después de que su turno se cerró cuenta el día en que se cobró, con su turno en la lista, sin su corte (va en el día en que se hizo) | El corte del día como el de eleventa |
| ¿Cómo se guarda un archivo desde la caja (el Excel)? | Con «Guardar como» de Windows en la ventana de la caja: empieza en Documentos y después en la carpeta del último que se guardó (mientras la caja siga abierta), con el nombre que propone la caja principal («Ventas 2026-10.xlsx»); si ya existe, Windows pregunta si se reemplaza. En la caja del navegador, una descarga. Al lado del botón se lee dónde quedó o que se canceló | Entrega 9, parte 2 |
| ¿Qué lleva cada Excel? | Lo que se ve, con sus filtros y sin las páginas, una hoja por tabla; sin «Ver costos, utilidad y margen», sin la utilidad ni el costo (ni sus columnas vacías); los movimientos y los tickets de «Ventas por período», hasta 60,000 por archivo (con más, se pide elegir menos días o un filtro: mientras se arma, cada celda ocupa memoria del servicio de la caja principal); de lo que vale el inventario, cada departamento y los productos de la derecha con su filtro | Entrega 9, parte 2 |
| ¿Dónde va «Ventas por período» y qué cuenta? | En Reportes, con «Ver reportes de ventas» (en eleventa está en F3): un botón que la abre ahí mismo, con el acomodo de las tareas del inventario. Abre en hoy; los tickets del primero al último, de 100 en 100. Cuenta como el corte del día, día por día: un ticket cancelado se lista el día en que se cobró, pero no cuenta en lo vendido; lo devuelto y las cancelaciones son los que se hicieron en esos días, también de tickets de antes (de una caja, los de sus tickets), como en el corte del día desde la revisión del PR #131; lo devuelto se resta; las formas de pago, sin el redondeo al peso. El historial de eleventa no se lista (no trae caja, cajero ni forma de pago): se dice cuánto hay. ← → llevan al mismo largo antes o después. En el piloto, sin el historial | Entrega 9, parte 2 |
| ¿Qué lleva el resumen impreso de «Ventas por período»? | Lo de cada día (los tickets y lo vendido; lo devuelto y las formas de pago que no son efectivo, si las hubo), las formas de pago del periodo y los totales; no cada ticket | Entrega 9, parte 2 |
| Las fechas de «Ventas por período» (revisión del PR #134) | Del 1 de enero de 2000 a hoy y hasta tres años a la vez: un año mal escrito («26») pedía siglos de días. Lo escrito se acomoda solo (antes de 2000, el 1 de enero de 2000; a más de tres años, el otro día lo sigue) y la caja principal también lo revisa. ← → van al largo que se eligió (un mes, una semana o tantos días), aunque lo que se ve esté cortado en hoy o empiece un día 1 | Entrega 9, parte 2 |
| El resumen impreso de muchos días (revisión del PR #134) | Hasta 31 días, cada día; hasta tres meses, cada semana (de lunes a domingo, cortada en los días que se pidieron); más, cada mes. Sin preguntar: así nunca pasa de unos 40 renglones de periodos | Entrega 9, parte 2 |
| Un Excel que tarda (revisión del PR #134) | La caja lo espera hasta dos minutos (lo demás de atrás, 15 s); si tarda más, dice que la caja principal sigue armándolo y no pasa a sin conexión (si de verdad se fue, el latido lo nota) | Entrega 9, parte 2 |
| «Ventas por período» de una caja (revisión del PR #134) | Lo devuelto y lo cancelado son los de sus tickets, se hayan hecho en ella o en otra (el corte del día no se separa así); la pantalla, el Excel y el papel lo dicen | Entrega 9, parte 2 |
| Importar y exportar los productos en Excel | Un solo botón, «Productos en Excel», abajo de la lista de Productos; exporta quien ve Productos e importa quien cambia precios; cada producto por su código (uno nuevo, con una variante; sin código, por su clave escondida); siempre la vista antes y Ctrl+Enter; una columna que no viene no cambia nada y una celda vacía quita lo que se puede quitar; no se importan la existencia, el costo, la unidad ni lo que trae una caja; el renglón con algo mal se ignora completo (con precios mal, solo los que los cambian); lo «por completar» queda completo; departamentos y marcas nuevos se dan de alta; debajo del costo se ignora; un código sin sus ceros se ignora; hasta 10,000 renglones y 8 MB; en el piloto no se importa | Productos en Excel |
| Productos en Excel, después de la revisión del PR #135 | Lo que cambió después de exportar va aparte hasta «Aplicarlos de todos modos» (sin la versión en el Excel, todo lo que ya existe); «Se vende» de todo el producto (todas en «No», el producto deja de venderse); un renglón nuevo, siempre mercancía; un código nuevo que parece otro sin sus ceros, se avisa; los códigos con coma o punto y coma no van en las listas de códigos ni se quitan; adivinar el costo probando precios se acepta, como en «Cambiar precios»; lo que se volvió a cambiar con el mismo Excel también va aparte; el «Precio» de una caja es el más bajo de los suyos | Productos en Excel |
| ¿Se avisa de un precio que el Excel deja en más del doble? (2026-10-25) | Sí, con lo que conviene revisar: el menudeo, una escala o el precio de una caja que queda en más del doble del que tiene va primero y resaltado, como lo que baja, con «sube a más del doble» y, debajo, lo que casi siempre pasó: con la configuración de México, Excel toma la coma como la de los miles donde se escriba, así «12,50» se guarda como el número 1250 y llega como $1,250.00 (es un número y no un texto, así que no se rechaza como coma de decimales). Justo el doble no se resalta. Sin precio de antes no hay con qué comparar: un producto nuevo, una escala o una caja que no tenía, o uno sin precio (los de eleventa con precio 0 llegan así) no se resaltan, porque ponerles el primero es completarlos; desde $0 tampoco (cualquier precio sería «más del doble», y ninguno se guarda así). Lo demás no cambia: los mismos rechazos, y se aplica con el mismo botón; el resaltado es para que se vea | Productos en Excel |
| Dejar eleventa | ~~En dos pasos: primero el modo multicaja con el puente escribiendo; al final, apagar el puente cuando el POS tenga la entrega 9 y un mes que cuadre con eleventa~~ **Lo cambió el dueño el 2026-11-28:** poco a poco, sin día D (la fila «¿Se deja eleventa de golpe o poco a poco?») | Piloto |
| ¿La caja de la tienda se actualiza desde el POS? (dueño, 2026-11-28) | **Sí.** Configuración › Actualización era solo de la caja de prueba desde que se hizo (2026-10-10) y nunca se pasó a la instalación de la tienda: no lo decidió el dueño. Ahora también está en la de la tienda: busca el instalador de siempre (`PapeleriaPos-Instalador-1.0.<n>`, solo de `main` y más nuevo que el instalado), lo baja con el token guardado en la PC y lo abre con sus páginas, para no iniciar sesión en GitHub en una PC de la tienda. **El dueño, 2026-12-03 (D10):** ese token, de solo lectura, y «Actualización», solo para quien tiene «Configuración de la tienda» (por hacer) | Hecho |
| ¿Se deja eleventa de golpe o poco a poco? (dueño, 2026-11-28) | **Poco a poco, no de golpe.** Mientras eleventa siga siendo el oficial, lo que se dé de alta en el POS tiene que llegar a eleventa: **el puente aprende a crear productos** (hoy dice «No está en eleventa: dalo de alta allá»), igual que ya escribe ventas y ajustes y que va a escribir nombre, código y departamento (observados en la matriz el 2026-11-27). Antes de programarlo se mira en la tienda cómo da de alta eleventa un producto (sin y con existencia inicial, a granel, con mayoreo, si la otra caja lo ve sin reiniciar, código repetido y eliminarlo); lo que ya se sabe de la copia: `ID` por disparador (`GEN_PRODUCTOS_ID`), el código es la llave primaria, cada producto tiene su `INVENTARIO_BALANCES` y la existencia inicial entra como un recibo («Alta inicial de producto»). Falta decidir cómo baja a eleventa un producto con variantes o presentaciones del POS (eleventa no las tiene: ¿un producto de eleventa por cada código?) | Piloto; por observar el 28-29 de noviembre |
| La ganancia del día, con Telegram en pausa | En el corte del día, para quien tiene «Ver costos, utilidad y margen», como el de eleventa | El corte del día como el de eleventa |
| Las tres impresoras de inyección | Van con la entrega 4, después de alcanzar a eleventa (meta del 2026-10-15); mientras, Control Print sigue cobrando aparte. Se alinearon la fase 5 y [impresión](impresion.md). **Control Print se desinstaló el 2026-11-30** (dueño) | Plan |
| ¿Quién hace el corte de un turno? | ~~Solo quien tiene el permiso, como ya funciona~~ **Lo cambió el dueño el 2026-11-20:** cada cajero cierra el suyo, a ciegas y con su PIN; «Hacer el corte del turno de otro» queda para el de otro ([corte y «Salir»](propuestas/corte-y-salir.md)) | Propuesta |
| ¿Quién cierra el corte del día y cuándo se recuerda? | Quien tiene «ver y cerrar el corte del día» (por omisión, la primera cuenta). Se recuerda a la hora de cierre de Configuración › Tienda | Propuesta |
| ¿Pantalla táctil? | No por ahora: todo con teclado y ratón, con botones de buen tamaño | Propuesta |
| ¿Pedir el PIN otra vez tras unos minutos sin usar la caja? | No por ahora, como eleventa: estorba para cobrar rápido. Ctrl+U cambia de usuario | Propuesta |
| Las tres partes del puente (turno y corte, devoluciones de ida y vuelta, respaldos) | En un solo PR: los arreglos de la revisión tocan las tres | Puente (#109) |
| Empezar y terminar la temporada, la hoja y las tarjetas (entrega 13, parte 3) | Todo en Productos (no en Ctrl+M); el precio de entonces es el del primer día de la temporada pasada; el sugerido nunca baja un precio; una tarjeta cuenta como impresa al oprimir «Imprimir»; las consultas cuentan solo en línea (90 días, las 30 más); lo contado se guarda en la principal al escribirlo (pide «Conteo completo de un departamento») y al terminar entra contra lo que decía el sistema al contarlo; el precio de entonces no toma el de mayoreo; en el piloto, sin «Contado» | #123 |
| Las fotos de los productos (entrega 13, parte 2) | En la base (van en los respaldos), JPEG de 240 px sin recortar, una por variante; las sube quien tiene «Productos, precios y etiquetas» desde el celular (/conteo) o la PC (ficha F3, también Ctrl+V); «Quitar» sin confirmación; se aceptan fotos JPG de cámara de hasta 100 megapíxeles y lo demás (PNG, WebP, JPG progresivo) hasta 16, preparadas de una en una | #122 |
| El mostrador y las temporadas (entrega 13, parte 1) | Se acomoda en Ctrl+M › «Acomodar» (no en F3) con «Productos, precios y etiquetas»; un solo acomodo para todas las cajas; lugares de inicio «Repisa de arriba/abajo» y «Mesa de la entrada»; con el panel abierto, un número de hasta 4 cifras y Enter es la cantidad, salvo que sea el código de un producto (entonces entra ese producto); «45*» siempre es cantidad | #121 |
| La importación final al dejar eleventa | A la base de la tienda que ya existe, solo el historial y sin los tickets que mandó el puente (por su número y su marca, nunca por el folio); lo dudoso se lista, no se resuelve; con la caja cerrada | #120 |
| Cambiar precios de varios a la vez | Con «Poner un precio» además de porcentaje y cantidad; mayoreo en proporción y redondeo a $0.50 por omisión; el redondeo nunca va en contra de lo pedido ni deja $0; el mayoreo siempre más barato que el menudeo (si el redondeo lo rompe, la escala baja al paso de abajo o se queda; si nada cabe, el producto no cambia); en el piloto, las escalas del POS de un producto de eleventa solo suben hasta abajo de los precios de eleventa; hasta 1,000 a la vez; aplicar con Ctrl+Enter o el botón; el cobro cobra siempre la escala más barata que alcanza | #119 |
| Qué hacer con el ticket al cobrar | «Imprimir» (por omisión), «Ofrecerlo» (nunca pregunta antes de cobrar: se ofrece con Ctrl+I hasta el siguiente escaneo) o «No imprimirlo»; para toda la tienda; lo fiado se imprime siempre; imprimirlo después: la primera vez, desde «Ventas del día» y sin motivo (no es una reimpresión, 2026-10-22), y las siguientes con «Reimprimir» y su motivo; sin conexión, «No imprimirlo» lo ofrece como «Ofrecerlo» (reimprimir no se puede sin la principal) | #118 |
| Ins: ¿«Varios» como en eleventa, o el artículo común como hasta hoy? | Como en eleventa: la cantidad y luego el código; el artículo común sigue en Ctrl+P. La barra dice «Ins Varios» (a 1366 no caben los dos). Lo que escanea el lector siempre es el código: si llega antes que la cantidad, se pide la cantidad, y si llega otro, el primero entra con una pieza. Lo tecleado es cantidad salvo que sea un código que existe; hasta 9999; Enter sin cantidad, una. Con el panel vacío, las demás teclas siguen funcionando. Revisión del PR #133: con un código esperando su cantidad, «3*otro» mete el primero con una pieza; F11 o Ins por error, con el panel que no se deja, regresan lo escrito al cuadro; sin copia (el navegador) el panel se abre antes de preguntar si lo escrito es un código; y su renglón toma su lugar en la cola antes de cerrar el panel, así F6 o F12 lo esperan | Ins «Varios» |
| La nota del ticket (F4 al cobrar) | Hasta 80 letras, dos renglones del ticket; F4 solo con el cursor en el cobro y sin ventana (fuera de él, y en el panel del abono, sigue siendo Inventario); en el piloto no va a eleventa. Revisión del PR #133: sin caracteres de control (el ticket ya no le manda a la impresora ninguno que venga en un texto libre: la nota, un motivo, un nombre), y con el cobro en camino ya no se cambia | F4 al cobrar |
| ¿El ticket que no salió se imprime sin motivo? | Sí, una vez, desde «Ventas del día» y sin el permiso de reimprimir; Ctrl+I («Ofrecerlo») también cuenta como su primera impresión; lo cobrado sin conexión cuenta como impreso; si se canceló o se devolvió algo, pide motivo; el «Reimprimir» de abajo (la última venta) sigue pidiendo motivo. Revisión del PR #133: Ctrl+I espera a la caja principal antes de imprimir (si otra caja ya lo imprimió, pide el motivo; sin conexión sale y no se anota), y «No imprimirlo» solo lo vuelve a marcar sin imprimir si después de ese trabajo no salió otro (la venta cuenta sus impresiones), y queda en la bitácora | Ventas del día |
| Cancelar una entrada o salida: ¿con qué permiso y quién? | Uno propio, «Cancelar una entrada o salida», en «Efectivo y corte», con motivo siempre, como cancelar un ticket o un abono. De inicio, el dueño sí y el cajero «No» (no «Con autorización»: «o puede o no puede»); a los usuarios que ya existen les llega como el de defecto («No») y el dueño se lo da a quien quiera. Solo en su caja y en su turno, antes del corte; abre el cajón; sin comprobante impreso ni aviso por Telegram (en pausa). En el piloto no se ofrece, ni para la salida de una devolución hecha en eleventa. Revisión del PR #133: el corte Z lee todo dentro de su transacción, así una cancelación a la vez espera y ya no entra; si se pierde la respuesta, Enter la manda otra vez con el mismo Id y no se cancela dos veces; el historial de cortes y el corte sin conexión también dicen cuántas se cancelaron | F7/F8 |
| «Respaldar ahora»: ¿quién y cómo? | Configuración › Respaldos, con «Configuración de la tienda» (el grupo se ve o no se ve); el archivo `pos-AAAA-MM-DD-ahora-HHmm.db`, junto a los demás y con la misma limpieza de 30 días; restaurar desde la pantalla, entonces no (ya está desde el 2026-10-23, abajo). Revisión del PR #133: en segundo plano (contesta enseguida y la pantalla pregunta cada segundo cómo va; uno a la vez), la limpieza que falla se dice aparte y no como respaldo fallido, y el temporal de una copia que falla se borra (la limpieza borra los que se quedaron de otro día) | Configuración |
| La memoria del servicio (370–420 MB al final de un día pico en la PC de desarrollo; meta: 300 MB) | Medirla primero en la caja principal real con el simulador; si allá pasa de 300 MB, probar el otro modo de memoria de .NET (baja a ~307 MB, pero el cobro más lento sube de 33 a 97 ms) o ajustar la meta. **Cambió el 2026-11-04:** se pasó al modo de estación sin medir en la tienda, porque lo medido en esa auditoría no muestra costo para el cobro ([la auditoría](#2026-11-04-la-auditoría-antes-de-cerrar-el-piloto)). Sigue arriba de la meta: 403 MB al final de esa medición. **Lo cambió el dueño el 2026-12-03 (D15):** la meta sube a unos 500 MB: «la principal tiene memoria de sobra, pero la caja 2 no, aun así 500 no creo que sea problemático y más importante sería cuidar los recursos del cpu, aun así anota medir aunque dudo que se pueda hacer pronto» | #117 |
| La red de la tienda en el POS | La caja se cambia a la IP comprobada de la principal si la guardada (también por nombre) deja de contestar; en la principal sin internet ni router, la franja no dice «no desconectes nada»; en el piloto, ping a la PC de eleventa; «Volver a buscarla» solo con el ratón; el detalle del Wi-Fi apagado por omisión | #116 |
| La llave propia de la caja principal | Para que una copia de la base en otra PC no se haga pasar por ella. **Consecuencia:** si se reinstala o se cambia la PC principal (o se restaura en la de repuesto), hay que dar de alta otra vez cada caja con el PIN del dueño. **Cambió el 2026-11-11:** al mudar la base con el instalador, la caja de la PC de antes conserva su alta sin PIN; las de otras PC y los celulares, otra vez ([la mudanza](#2026-11-11-la-mudanza-de-la-base-dentro-del-instalador)) | #116 |
| El corte del día como el de eleventa | Las devoluciones del día se restan de la utilidad y de su departamento; recordatorio a la hora de cierre (21:00 si no se configura), sin recordatorio en el piloto; las ventas por departamento las ve quien ve el corte, la utilidad solo con «Ver costos»; un día que no se cerró antes de medianoche se queda «sin cerrar» (solo se cierra el de hoy) | #115 |
| Inventario como eleventa: lo que vale, movimientos y bajos | Sin exportar a Excel por ahora (ya se exportan desde el 2026-10-22, entrega 9, parte 2); mínimo y máximo por variante para todas las sucursales; costos solo con «Ver costos»; «Pedir» en piezas; cinco detalles más en el PR | #114 |
| Ventas de otros días e historial de cortes: quién ve qué, topes y detalles | Otro día u otra caja con «Ver reportes de ventas»; buscar un folio con su serie, cualquiera (solo el número, sin el permiso, busca en esta caja); el historial, quien hace cortes; ocho detalles más en el PR | #113 |
| En el piloto, ¿qué devoluciones hace la caja 2? | Solo las de tickets del turno de eleventa en curso de la caja 2, que el puente sabe escribir. Los de otro turno, otra caja o la principal se devuelven en el eleventa que está abierto en esa misma caja, y la devolución llega sola con la lectura. Así no hay que adivinar qué devolución anotada a mano en eleventa corresponde a cuál (tres revisiones encontraron casos que se perdían o se duplicaban). Cuando se vea en la tienda cómo anota eleventa una devolución de otro turno, el puente puede aprender a escribirla y la caja 2 tomarlas también | Puente (#109) |
| Una anotación a mano en eleventa que no cuadra exacto | «Resolverlo a mano» con «Configuración de la tienda» y nota en la bitácora; mientras se decide, la existencia sigue a eleventa (sin congelarla) | Puente (#109) |
| Al devolver en la caja 2 un ticket cobrado en eleventa, ¿el dinero al peso o exacto? | Exacto al centavo, como lo devuelve eleventa ($9.50, no $10): así el ticket de eleventa queda en cero y el cajón cuadra con lo que anota eleventa. Lo que cobró la propia caja se sigue devolviendo al peso, porque se cobró redondeado | Puente (#109) |
| ¿La prueba con una persona real lee la configuración de la PC (`servicio.json`)? (2026-10-21) | No: tiene su propia carpeta y puede estar en la misma PC que el servicio de verdad, y tomaría su puente con eleventa. Se sigue configurando solo con lo que le pasa su caja al arrancarlo, como antes | Paso 6 del piloto |
| ¿Qué versión llevan los programas y de dónde sale el paquete para actualizar? (2026-10-21) | 1.0.<número de la corrida> del «Instalador de prueba», el mismo número que su instalador; la misma corrida deja el paquete como otro artefacto (con todas las pruebas antes). Lo compilado a mano sale como 0.0.0-local, y `actualizar.ps1` solo lo pone con `-Forzar` | Paso 6 del piloto |
| Si el `appsettings.json` instalado trae ajustes propios (como se configuraba antes), ¿qué hace `actualizar.ps1`? (2026-10-21) | No sigue y dice cuáles (solo los nombres, nunca un valor): van en `servicio.json`. Con `-Forzar` sigue sin ellos, y el de antes queda en el respaldo | Paso 6 del piloto |
| Si la base ya tiene el aviso de dañada, ¿se actualiza? (2026-10-21) | No: primero se restaura el respaldo de antes del apagón (actualizar no lo arregla, y regresar por ese aviso no ayudaría). Con `-Forzar` sí, y ese aviso ya no hace regresar | Paso 6 del piloto |
| Si falta `servicio.json`, ¿lo pone `actualizar.ps1`? (2026-10-21) | Sí, la plantilla sin ajustes (nunca encima de uno que ya esté): así siempre está, y una cuenta común de Windows no puede ponerlo (en ProgramData se pueden crear archivos nuevos) | Paso 6 del piloto |
| ¿Las promociones se aplican en la caja 2 durante el piloto? (2026-10-22) | No: los precios se ponen en eleventa (2026-10-10). Si la caja 2 aplicara las suyas, cobraría distinto que la caja de eleventa por lo mismo el mismo día; lo de temporada (el F11 al costo) se sigue haciendo allá. Con la lectura de eleventa prendida, el catálogo del servicio no lleva promociones (ni la copia ni el cobro las aplican) y Productos › Promociones solo las consulta, con la nota de por qué; terminarlas sí se puede. Al dejar eleventa se prenden solas | Promociones |
| Las promociones: cómo cuentan y qué gana (2026-10-22) | El 3×2 y el segundo a mitad cuentan cada producto aparte, en piezas como el mayoreo (no juntan productos distintos de un departamento); no se acumulan: la que deja menos, también contra el mayoreo (en un empate, el mayoreo); el descuento a mano (Ctrl+D) va encima de la promoción; el costo se revisa al guardarla, con su precio más bajo (también el de una presentación con precio propio); «Dejar al costo» al centavo hacia arriba, desde hoy y por un mes, para quien ve la utilidad; el nombre, de hasta 40 letras (sale en el ticket) | Promociones |
| El descuento del cliente registrado con una promoción (2026-10-22, revisión del PR #132) | No se acumulan: en cada renglón se queda lo que más le conviene al cliente, la promoción o su precio con su descuento (como la promoción contra el mayoreo; en un empate, su descuento). Con la promoción, su descuento queda en pausa en el renglón y vuelve si deja de convenirle (otra cantidad). Antes iba encima y una promoción «al costo» pedía autorización al cobrar | Promociones |
| Lo que después queda debajo del costo (2026-10-22, revisión del PR #132) | No la lleva: un producto que llega a su departamento o su marca, o al que le baja el precio o le sube el costo, y con ella quedaría debajo de lo que cuesta, se queda fuera (las cajas no se la aplican y el cajero no se entera) mientras no se autorice; el detalle lo dice («Fuera por el costo»). Se autoriza guardándola otra vez con «Vender debajo del costo» o con la autorización de quien lo tiene: guardada así, la llevan todos aunque queden debajo, también lo que llegue después. Quien puede vender debajo del costo ve antes cuáles y la guarda otra vez para dejarla así. Antes, lo que llegaba después se vendía debajo del costo sin autorización | Promociones |
| Las promociones en varias sucursales (2026-10-22, revisión del PR #132) | Al guardarla se revisa el costo con los precios y costos de la sucursal de la caja donde se guarda; en otra sucursal, lo que allí quedaría debajo se queda fuera si no se autorizó, con sus precios y costos. La tienda tiene una sucursal | Promociones |
| El día de la caja al cobrar promociones (2026-10-22, revisión del PR #132) | La caja principal acepta el de la caja si es el suyo o, a menos de una hora de su medianoche, el de al lado (un reloj unos minutos atrás o adelante). Si no, cobra con el suyo y su respuesta lo dice: la caja pone el ticket al día con ese día, avisa que la fecha de la PC está mal y el siguiente cobro pasa (no se repite). Antes aceptaba un día de diferencia a cualquier hora | Promociones |
| Los kits (2026-10-22) | Pospuestos: no hay kits en la base de eleventa («No la usan», [paridad](paridad-eleventa.md#productos-y-precios)) | Promociones |
| Restaurar un respaldo: ¿quién y cómo? (2026-10-23) | Quien tiene «Configuración de la tienda» (el dueño), con su PIN otra vez, desde Configuración › Respaldos de cualquier caja; cualquier respaldo de la carpeta (diario, corte Z o «Respaldar ahora»), revisado antes de pedirlo y otra vez al ponerlo. La base de antes se aparta junto a la base y nunca se borra (se borra a mano). En la pantalla, los 8 más recientes y «Ver todos» | Restaurar |
| ¿Cómo se reinicia la caja principal para restaurar? (2026-10-23) | Se detiene con calma y sale con el código 1: Windows lo toma como una falla y la vuelve a arrancar con las acciones de recuperación que ya pone `instalar-servicio.ps1` (no hace falta cambiarlas). Restaurar con el servicio en marcha (como «Empezar de cero» de la prueba) se descartó: la base cambiaría debajo de lo que la tiene abierta (el puente, las cajas a media venta) y no habría dónde apartar la de antes con su -wal. Por verse en la tienda: que vuelva solo | Restaurar |
| En el piloto, ¿se niega restaurar un respaldo de antes de lo último que se mandó a eleventa, o se marca lo mandado? (2026-10-23) | Ninguna de las dos: se restaura siempre y lo pendiente queda como «ya se intentó». Negarlo dejaría sin restaurar justo cuando hace falta (el puente escribe cada venta: casi cualquier respaldo es anterior a lo último que mandó). Marcarlo como mandado perdería lo que de verdad nunca llegó (eleventa sin red). Cada intento ya busca en eleventa la marca de lo suyo antes de escribir: lo que ya está queda como enviado sin escribir otra vez; y con «ya se intentó», cancelar, dejar por revisar, las existencias y los folios también lo buscan allá antes | Restaurar |
| Las cajas después de restaurar (2026-10-23) | En cuanto ven la base nueva (en cada arranque de la caja principal), antes de subir: le dicen su turno abierto, con su mismo Id (si se restauró un respaldo de antes de abrirlo, se vuelve a dar de alta, con su fondo y su hora, y lo vendido sin conexión entra ahí) y su último folio (la serie sigue después; si no, la caja principal volvería a dar folios ya impresos). Un turno que se abrió sin conexión y espera en la bandeja sube con ella, en su orden. Lo que la caja tenía encima de la copia de la base de antes no se queda | Restaurar |
| ¿Cuánto espacio libre pide restaurar? (revisión del PR #136, 2026-10-24) | El tamaño del respaldo más la mitad, y nunca menos de 64 MB más: la copia, y lugar para migrar y seguir escribiendo. Se revisa al pedirlo, otra vez al arrancar y en `restaurar.ps1` antes de detener el servicio; si no cabe, lo dice y no toca nada. Si el disco se llena de todos modos a media copia, la copia se borra y la base se queda | Restaurar |
| Si a media restauración el respaldo ya no se puede poner (2026-10-24) | La base de antes regresa sola a su lugar (primero su -wal y lo demás, la base al final) y queda como «no se restauró», con el porqué. Antes el servicio no arrancaba hasta que alguien moviera archivos a mano. Lo mismo en `restaurar.ps1`, que además deja el servicio como estaba | Restaurar |
| Un pedido de restaurar que no se puede leer, o la base que falta a media restauración (2026-10-24) | No arranca: Windows lo vuelve a intentar (al minuto, y así), y para entonces el antivirus ya soltó el pedido. Uno que no se entiende se aparta. Sin la base y con rastro de una restauración (el pedido o la copia), nunca arranca con una vacía: el registro de Windows dice dónde está la de antes y la copia. Sin rastro (la primera vez), la migración la hace, como siempre | Restaurar |
| La revisión del respaldo (2026-10-24) | La completa (`integrity_check`), no la rápida: también que cada índice cuadre con su tabla (un índice que no cuadra da búsquedas y cuentas equivocadas sin que nada truene). Tarda más: la pantalla dice «Revisando el respaldo…» y que con una base grande son unos segundos. La revisión al arrancar después de un apagón sigue siendo la rápida | Restaurar |
| Un respaldo que hizo una versión más nueva del programa (2026-10-24) | No se restaura: «actualiza el programa de la caja principal antes de restaurarlo, o elige uno de antes» (con cambios en la base que esta versión no conoce, una columna que no llena haría fallar los cobros). `restaurar.ps1` no lo puede revisar (PowerShell no abre la base): lo revisa el servicio al arrancar y, si es así, no arranca con él; el script enseña lo que dijo | Restaurar |
| El turno que una caja abrió después del respaldo, si en el respaldo sigue abierto el de antes (2026-10-24) | La caja lo guarda aparte y la franja lo dice: hacer otra vez el corte Z del de antes (en el piloto lo cierra solo la lectura del corte de eleventa); en cuanto se cierra, el suyo se da de alta solo, con su mismo Id y su fondo, y sube lo que se cobró en él. Mientras, la caja está en el turno que dice la caja principal (el de antes): se puede cobrar en él, y la franja pide no hacerlo. Por revisar: si conviene bloquear el cobro en ese turno | Restaurar |
| Lo que el puente vuelve a mandar y ya estaba en eleventa (2026-10-24) | Su folio no se cambia nunca (pudo salir impreso): si otra caja tiene el mismo, queda como repetido, como en la revisión tardía. Antes tomaba el siguiente, pensando que el folio todavía no se había entregado; eso sigue solo justo después de guardar. Por revisar: el caso raro de un intento que se cortó al confirmar ya no toma el siguiente, queda como repetido | Restaurar |
| El respaldo «Al restaurar» (2026-10-24) | Al arrancar con un respaldo restaurado, ya migrado y anotado, la caja principal hace su respaldo (`pos-AAAA-MM-DD-restaurado-HHmm.db`, «Al restaurar» en la lista): así lo más reciente de la carpeta es de la base restaurada, y no de la que se dejó (la diaria de hoy ya se había hecho con aquella) | Restaurar |
| Dos lugares del puente que se quedan del lado seguro después de restaurar (2026-10-24) | Una devolución de la ida que ya había llegado a eleventa y regresó pendiente cuenta como que no (retiene de más), y una devolución cuya venta regresó pendiente no se busca allá («dejar por revisar» la pide anotar a mano): se dejan así, dichos en el código y en la advertencia del piloto, hasta que el puente vuelva a mandar lo que regresó | Restaurar |
| Lo que la base de la tienda del 2026-10-24 dice que no se usa (las notas en el ticket, el corte por correo, el límite de efectivo, cancelar entradas o salidas) | Ya no se mira en la tienda ni hace falta en el piloto: la nota no va a eleventa y cancelar una entrada o salida no se ofrece en el piloto, como ya estaban. El corte por correo no se hace | [Paridad](paridad-eleventa.md) |
| Buscar un producto por su nombre de antes, si la depuración se lo cambia | Va con lo que eleventa no tiene: allá tampoco se guarda el nombre de antes | [Paridad](paridad-eleventa.md#3-después-lo-que-eleventa-no-tiene) |
| «Agregar inventario» (2026-10-24): ¿un movimiento propio o una compra? | Un tipo propio al final de `TipoMovimiento` («Agregar inventario»): el kardex de la ficha y los últimos movimientos solo traen el tipo, y filtrar «Compras» o contar lo que llegó por tipo lo habría mezclado con las compras de un proveedor. La existencia y el promedio, como una compra: el mismo movimiento con lo que vale lo que entra. No toca el último costo de los proveedores (no hay proveedor) | Agregar inventario |
| ¿Quién agrega inventario? (2026-10-24) | Su permiso propio, en Inventario junto a «Recibir mercancía a ciegas», solo «Puede» o «No», como Administración (no hay paso para pedir la autorización). Al llegar, «Puede» quien recibía en «Puede» (de inicio, el cajero también: en la tienda se agrega en la caja todo el día) y «No» los demás, también en los de defecto. No da «Movimientos» (el cajero no los ve): lo de hoy está en la misma página | Agregar inventario |
| ¿Quién ve y cambia el costo al agregar? (2026-10-24) | Quien ve hoy los costos de los productos: «Compras: la nota y los costos» o «Ver costos, utilidad y margen» (de inicio, el encargado y el dueño). Los demás agregan al costo de ahora, sin verlo; si una caja manda un costo de quien no los ve, el servicio lo rechaza | Agregar inventario |
| ¿Cuál es «el costo de ahora»? (2026-10-24) | El promedio de lo que hay; sin existencia (o sin costo en ella), su «último costo», el mismo de todo el POS (revisión del PR #138): el último de un proveedor (la compra o la importación) o el de lo último agregado con costo, el más reciente. Sin ninguno, quien ve costos lo escribe (también $0) y los demás agregan a $0 (sale en «Sin costo» de lo que vale el inventario), y eso no se vuelve un costo conocido. Si quien ve costos deja el que está puesto (o lo borra), entra al de ese momento, sin redondear | Agregar inventario |
| Las cantidades al agregar (2026-10-24) | En la unidad del producto (piezas, metros, kilos o litros), como los ajustes, las mermas y eleventa: al escanear el código de una caja se avisa cuántas piezas trae y que van piezas. Con la regla de los números del POS, la de los productos en Excel (revisión del PR #138): el punto es el decimal (hasta tres decimales) y la coma solo separa los miles, en «Cuántos llegaron» y en el costo; «1,000» son mil y una coma que podría ser de decimales («2,5», «12,50») se pide con punto. En piezas, enteras y sin punto. De 1 a 99,999 por entrada (en la venta el tope es 9,999; aquí más, por lo que se vende por hoja). El costo, de $0 a $100,000.00, como los precios | Agregar inventario |
| Después de agregar (2026-10-24) | Enter agrega (también desde el costo; desde el 2026-11-21, quien ve los costos pasa con Enter de «Cuántos llegaron» al costo, y el Enter de ahí agrega) y deja el cursor en el código; Esc regresa a las tareas (mientras se guarda, espera la respuesta). Sin deshacer: se corrige con un ajuste, como en eleventa. Sin aviso por Telegram (en pausa) y sin revisar el margen si el costo sube (el precio no cambia solo; se ve en Productos › «Margen bajo»). «Lo agregado hoy», el de la sucursal, de lo más reciente a lo más viejo y hasta 200 | Agregar inventario |
| El «último costo» con lo agregado (2026-10-24, revisión del PR #138) | Uno solo para todo el POS: el más reciente entre el último de un proveedor y el de lo último agregado con costo de verdad (escrito, o el de ese momento si lo había); la importación de eleventa, sin fecha, es el más viejo, y en un empate gana lo agregado. Cada uno se queda en su tabla (no se inventa un proveedor). Lo agregado a $0 porque no se conocía ninguno no cuenta; un $0 escrito (lo regaló el proveedor), sí. El sugerido de compra sigue con el costo del proveedor a quien se le pide y, sin él, este | Agregar inventario |
| Si no contesta al agregar (2026-10-24, revisión del PR #138) | Lo mismo (el producto, cuántos, el costo, quién y la caja) se manda con el mismo Id hasta que el servicio conteste, también al salir con Esc y volver a entrar (lo recuerda la venta, no la tarea): si ya había llegado, dice «Ya se había agregado». La página dice que no se sabe si se guardó, vuelve a leer «Lo agregado hoy» y pide revisarlo antes de repetir. Otra cantidad u otro costo es otra entrada. El mismo Id con otro contenido se rechaza (409) sin agregar nada. Esc mientras se guarda se queda y espera la respuesta; si se sale a otra página o cambia el usuario, lo que contestó se dice al volver a la tarea | Agregar inventario |
| Un código escaneado en un campo de números (2026-10-24, revisión del PR #138) | En «Cuántos llegaron» y en el costo, caja.js reconoce el ritmo del lector como en el cobro (4 o más caracteres en ráfaga): el campo vuelve a lo que tenía, su Enter no guarda y el código es el siguiente producto; lo escrito para el de antes no se agrega y la página lo dice. Si el código no es de ningún producto, el de antes se queda con lo escrito y el cursor en su campo. De 1 a 3 caracteres no se distingue de alguien que teclea rápido: en la copia de la base de la tienda del 2026-10-24 son 3 productos, con códigos de 1 o 2 cifras (los de 4 y 5 cifras, 15, sí se reconocen) | Agregar inventario |
| La existencia que se lee para escribirla (2026-10-24, revisión del PR #138) | Con el candado de escritura ya tomado, como al agregar inventario: ajustes, mermas, cerrar una compra, el conteo del día, abrir un paquete y la depuración (dar de baja, juntar, cambiar la unidad). Lo que otra caja agrega o vende mientras tanto espera unos milisegundos en lugar de perderse de la existencia | Inventario |
| El dinero en todas las pantallas (2026-10-24, revisión del PR #138) | Con la regla de los números del POS, la del Excel: el punto es el decimal y la coma solo separa los miles, de tres en tres; lo demás se rechaza con un mensaje que dice cómo escribirlo («Los centavos van con punto: 12.50»), nunca se reinterpreta. En la caja, además, sin espacios por dentro (en el Excel sí, los de los miles). El porcentaje del descuento y el de cambiar precios de varios, con la misma regla, porque van en el mismo campo que el monto; las cantidades y los demás porcentajes, con la misma regla (fila siguiente) | Dinero |
| Las cantidades y los porcentajes (2026-10-24, revisión del PR #138) | La misma regla que el dinero en toda la caja: el punto es el decimal y la coma solo separa los miles («1,000*código» son mil); «2,5» se pide con punto, nunca se toma como 25 ni como 2.5. El mostrador y la venta leen igual. En la venta lo rechazado no agrega nada, no pregunta nada a la caja principal y regresa al cuadro con su código (solo si está vacío; en «Varios», se queda en su panel: fila «Lo rechazado en el cuadro de captura»); el aviso sale donde se escribió. Las fracciones, como antes, solo donde la unidad las admite; las piezas de «Recibir mercancía», los paquetes y lo de las promociones van enteros | Venta |
| Lo rechazado en el cuadro de captura (2026-10-25, revisión de la coma) | Regresa solo si el cuadro está vacío y seleccionado (un escaneo lo reemplaza; nunca se pega ni pisa). Mientras un «N*código» rechazado siga en el cuadro, F12 y Enter no cobran y lo dicen («Corrige o borra lo del cuadro antes de cobrar»); una cantidad sola rechazada («2,5» antes de un rápido o de F11) no detiene el cobro. Si ya no está en el cuadro, se recuerda bajo el cuadro y en el cobro sin detenerlo (no hay segundo Enter), hasta volver a escribir ese código, borrarlo, Esc o el ticket siguiente. En «Varios», la cantidad rechazada se queda en su panel y el código espera la buena: ni una pieza adivinada ni Enter vacío como «una» | Venta |
| Tres decimales en el dinero (2026-10-25, revisión de la coma) | No se adivinan («1.500» podría ser mil quinientos; se leía $1.50): «Si son 1,500 pesos, escríbelo 1500 o 1,500; los centavos van con dos decimales». En todos los campos de dinero, también el costo de «Agregar inventario» («12.505» ya no entra como $12.51). «1,000.» y «1000.» son mil | Dinero |
| Enteros y porcentajes (2026-10-25, revisión de la coma) | Un entero no lleva punto («1.000», «3.0»): se dice cómo escribirlo. Un porcentaje no lleva «$» («$5» son pesos), en todos los campos de porcentaje; el límite del descuento en los permisos va de más de 0 a 100 %, y el de una promoción, de más de 0 a menos de 100 % (como ya lo pedía el servicio) | Dinero |
| En el piloto, ¿de dónde salen el mínimo y el máximo de los productos de eleventa? (2026-10-24) | De eleventa: el inventario se lleva allá, así que eleventa manda también en los mínimos. La lectura los pone cada vez (también si allá los quitan) y en la caja 2 no se cambian: la ficha los enseña con la nota de lo demás de eleventa, sin mandarlos, y el servicio lo rechaza. Lo dado de alta aquí sigue con los suyos y un servicio no los lleva (volver servicio un producto de eleventa sí se puede). Antes eran del POS y en el piloto se ponían aquí | Mínimos de eleventa |
| ¿La importación final trae los mínimos de eleventa? (2026-10-24) | Solo a los productos de eleventa que aquí no tienen ninguno, y una sola vez: si la base no los trajo ya (una base armada antes de que la importación los trajera, sin la lectura del piloto). La base nueva, la lectura del piloto y la primera importación final que los trae dejan la marca; desde ahí son del POS: repetirla, también después de arrancar, no regresa los de eleventa, ni el que se quitó en F3 (revisión del PR #139) | Mínimos de eleventa |
| Lo devuelto en partes de un ticket cobrado en eleventa (2026-10-24) | Con la regla de la caja (lo acumulado redondeado), pero menos lo que de verdad ya salió de esa línea y no menos lo que diría la regla: eleventa redondea a su modo lo que devuelve allá, y así lo devuelto suma siempre lo que le toca y lo que completa la línea es justo lo que le queda en eleventa. Con lo que salió por la misma regla, es la de la caja | Devoluciones del puente |
| Un mínimo de eleventa que el POS no acepta (2026-10-24) | 0 o vacío es sin mínimo (o sin máximo); media pieza en un producto por pieza o más de un millón no se toman y se avisan (en la lectura se queda lo de antes); un máximo menor que el mínimo se deja fuera y queda el mínimo. En la tienda todos son enteros e iguales al máximo, y el mínimo igual al máximo el POS lo acepta | Mínimos de eleventa |
| El mayoreo (F11) que cambia en eleventa de un producto que ya estaba (2026-10-24) | Llega, como el precio: si aquí está su escala (la deducida al importar o la decidida en F3), toma el precio nuevo, sin que el precio por pieza baje y luego suba con la cantidad (arriba del menudeo se queda sin cobrarse); si no, queda en «Mayoreo por revisar» (F3) con un aviso, como el de un producto nuevo. Solo se quita si eleventa se lo quita (el precio de mayoreo igual al menudeo, o en cero): que el menudeo baje un rato abajo de él no lo quita. El menudeo de antes que eleventa deja al subir el precio de uno sin mayoreo no es un mayoreo nuevo (si justo se pone un mayoreo igual al precio de antes al subirlo, tampoco se ve). Con una promoción por cantidad de eleventa de la misma cantidad, manda la promoción, y quitar una no se lleva la otra (revisión del PR #139). Desde cuántas no cambia: eleventa no lo tiene. Antes solo llegaba el de un producto nuevo | Lectura del piloto |
| Devolver en la caja 2 todo lo que le queda a un ticket (2026-10-24) | En eleventa va como su cancelación (con una parcial antes, la cancelación de lo que quedó), como lo hace la tienda: allá nunca queda un ticket vendido en cero y sin artículos. Aquí sigue siendo una devolución (cancelar es de otro permiso y solo del mismo día), y la ventana lo dice antes de confirmar. Si quedó para anotarla a mano, su anotación puede ser esa cancelación (revisión del PR #139) | Devoluciones del puente |
| Lo de eleventa a granel con la medida pieza, como las impresiones (2026-10-24), y con la medida KG (revisión del PR #139) | Una unidad nueva, «pieza a granel»: con fracciones y sin unidad en el ticket, la ficha y el Excel de productos. También lo que tiene la medida KG (206 a granel en la tienda): está desactivada, no hay báscula y casi todo eso se vende por pieza suelta o por metro; su unidad se decide en la depuración, y el aviso lo dice. Antes entraba como kilo. Lo vendido con fracciones con un código que ya no existe también entra así. En una base importada antes (la de la caja 2), la lectura corrige una vez ese kilo, con un aviso: en el piloto la unidad no se cambia aquí, y sin eso el ticket seguiría diciendo «kg». Si alguien puso un kilo a propósito antes del piloto, la lectura también lo pasa a pieza a granel; lo demás de la unidad no lo cambia | Importación y lectura |
| El descuento de la caja 2 en eleventa (revisión del PR #139) | Como lo deja eleventa (los 59 tickets con descuento de la base de la tienda): el renglón con `PORCENTAJE_DESCUENTO` contra su precio de antes del descuento (el de menudeo o, con F11, el de mayoreo) y su precio ya rebajado; el ticket con todo lo ahorrado contra el menudeo en `TOTAL_AHORRADO`, el mayoreo y el descuento. Cuenta como descuento lo rebajado con Ctrl+D, una promoción o el precio cambiado a la baja; el redondeo del efectivo, no. No es dinero: el total sigue siendo lo que entró a la caja | Puente |
| Los artículos comunes de eleventa en el historial (2026-10-24) | Un solo producto inactivo para todos, «Artículo común de eleventa», en el departamento de los comunes de eleventa; lo que no tiene departamento va al «- Sin Departamento -» de eleventa. Una base ya importada se queda como está: sus productos de antes siguen inactivos y no estorban | Importación |
| Un código de más de 20 letras en una venta de la caja 2 (2026-10-24) | No se recorta (en eleventa sería otro producto): la venta queda por revisar, para anotarla a mano, y la bandeja sigue. Eleventa guarda hasta 20 en sus ventas; en la tienda ninguno pasa de 20 | Puente |
| Las líneas viejas que una importación de antes leyó en $0 (2026-10-24) | La importación final las vuelve a escribir con su `PRECIO_USADO` y dice cuántas aparte, «Corregidos», no como cambiadas en eleventa | Importación final |
| ¿Qué guarda el servicio en su registro, y cuánto? (piloto alfa, 2026-10-25) | Un archivo por día, `registros\servicio-AAAA-MM-DD.log` junto a la base, 30 días, hasta 8 MB por día (pasado eso, solo los errores, y lo dice; pasado el doble, nada más ese día: revisión del PR #145). Lo del POS desde «Información»; lo de Microsoft y lo demás, desde «Aviso». Se escribe en un hilo aparte, de a varias líneas; si el archivo está tomado un momento, se reintenta. Nunca un secreto: el valor de todo ajuste o variable del servicio cuyo nombre termina en clave, código, token, password, pass, PIN, llave o secreto (también `ControlPrint__Codigo`, que viene en otro PR), un PIN con cualquier nombre en un JSON o la contraseña de una cadena de conexión se tachan (`***`), antes de recortar lo largo. En la prueba con una persona real no se escribe: su caja ya guarda con ese nombre lo que escribe su servicio | Piloto alfa |
| ¿Un renglón por cada intento a eleventa, aunque se repita? (2026-10-25) | Sí: el de al cobrar y cada vuelta (cada 30 s mientras eleventa no contesta), con su error, que es la historia que la bandeja borra al entrar. Sin el detalle técnico cuando es la red o lo que contestó eleventa; con él, lo inesperado. Y cada lectura (cada 5 min), aunque no cambie nada: con lo que tardó | Piloto alfa |
| Lo que esperó el cobro a eleventa, ¿cómo lo sabe la caja? (2026-10-25) | Viene con el ticket del cobro (`EsperaEleventaMs`): solo para su registro, no se imprime ni se ve. El servicio anota además por qué salió con el folio de la caja, si fue así | Piloto alfa |
| ¿Cuándo termina un turno para el resumen de los escaneos? (2026-10-25) | Con el corte Z de la caja nueva; en el piloto (el corte va en eleventa), cuando la caja entra a otro turno; y al cerrar la caja, lo que iba. Además, uno cada hora en punto si hubo escaneos | Piloto alfa |
| ¿De dónde sale la copia de la base para juntar los datos? (2026-10-25) | De «Respaldar ahora», con el usuario y el PIN de quien tiene «Configuración de la tienda» (el permiso de siempre); sin PIN, del respaldo más reciente (lo dice el `LEEME.txt`). Los CSV y la configuración sin secretos los saca de esa copia el programa del servicio (`datos-del-piloto`), nunca de la base en uso. Al .zip va otra copia de esa, sin secretos (revisión del PR #145): sin la huella del PIN de nadie, de la llave de cada caja ni los códigos de Telegram, compactada y revisada; el respaldo mismo no se toca | Piloto alfa |
| ¿De qué días junta el script? (2026-10-25) | Desde el primer día del piloto: el primero que la caja 2 mandó algo a eleventa (con el ensayo, ese día). Si no ha empezado, los últimos 30 días; `-Dias` o `-Desde` lo cambian | Piloto alfa |
| El ensayo: ¿dónde va la copia y cómo se regresa? (2026-10-25) | La base real se respalda por la red con el `gbak` de Firebird 2.0 (`-b -g`) y se restaura como archivo nuevo (`-c -v`, `PDVDATA-ENSAYO.FDB`) junto a la real, en la caja principal, servida por su mismo Firebird; al final se queda (revisión del PR #145: nunca se pide borrar algo junto a la base real; si la restauración se corta, otro nombre, `PDVDATA-ENSAYO-2.FDB`). La caja 2 respalda su base antes («Respaldar ahora», con su nombre anotado) y regresa a ese respaldo al terminar: si no, al ver la base real creería que eleventa se restauró y detendría el puente. El regreso apaga el puente (`Activo` y `Escribir` en `false`) y lo revisa en `api/eleventa/envios` (`"activo": false`), y después la bandeja vacía; escribir en la base real es otra decisión del dueño, con su respaldo y su regreso | Piloto alfa |
| El respaldo de eleventa del día, ¿de qué base? (2026-10-25) | De la que se escribe: cada respaldo lleva junto su `.origen` (la PC y la ruta, sin la clave), y el de la copia del ensayo no cuenta para la real, que se respalda antes de escribirle aunque sea el mismo día. Uno sin `.origen`, o con uno que no se deja leer, no cuenta para ninguna base (revisión del PR #145: antes contaba): se vuelve a respaldar; si el `.origen` no se puede escribir, el respaldo no se da por hecho y se reintenta en 5 minutos | Piloto alfa |
| Restaurar un respaldo de eleventa (.fbk) (2026-10-25) | Solo con el dueño y eleventa cerrado en las dos cajas (y el servicio de la caja 2 detenido): a un archivo nuevo con `gbak -c` de Firebird 2.0, y después se cambian los nombres en la caja principal; la base de antes se queda (`PDVDATA-ANTES-<fecha>.FDB`). Nunca encima de la base ni con el `gbak` de 2.5 | Piloto alfa |
| La clave de Firebird en el servicio (2026-10-25) | Solo en su variable `Eleventa__Clave`, como estaba decidido, con `poner-clave-eleventa.ps1` (sin que se vea; revisa que el servicio lea eleventa con ella); `-Quitar` la quita. Actualizar la conserva; desinstalar el servicio se la lleva | Piloto alfa |
| En el ensayo, ¿cómo se prueba «eleventa no contesta»? (revisión del PR #145, 2026-10-28) | Con `Puerto` en `3059` un momento (y de vuelta en `3050`), reiniciando el servicio, sin tocar la red: quitar el Wi-Fi de la caja 2 dejaba sin eleventa también al eleventa de esa caja. El lector se prueba con el eleventa de la caja 2 cerrado unos minutos (tiene el puerto COM) y se vuelve a abrir enseguida. Al final se ve en eleventa mismo que a la base real no llegó nada: los tickets después del folio anotado al empezar son solo ventas de la tienda | Piloto alfa |
| ¿Dónde deja el .zip `juntar-datos-piloto.ps1` si el Escritorio está en OneDrive? (revisión del PR #145, 2026-10-28) | En `C:\ProgramData\PapeleriaPos\datos-del-piloto`, y lo dice; igual si se escribe una carpeta de OneDrive. Revisa además todos los secretos del servicio (no solo la clave de eleventa): cada variable cuyo nombre es de un secreto | Piloto alfa |
| ¿Cómo se llaman los respaldos de eleventa del día? (segunda revisión del PR #145, 2026-10-29) | Uno por día y por base, con el nombre de la base: `eleventa-AAAA-MM-DD-PDVDATA.fbk`, el de la copia del ensayo `…-PDVDATA-ENSAYO.fbk`, cada uno con su `.origen`. Así el de una copia nunca toma el lugar del de la real ni se confunde con el de eleventa al restaurar. Los de antes, sin el nombre, se quitan a su tiempo. La base se compara sin los espacios ni los puntos del final y sin importar mayúsculas (como Windows) | Piloto alfa |
| ¿Con qué se pone la base nueva de la caja 2? (segunda revisión del PR #145, 2026-10-29) | Con `restaurar.ps1 -Carpeta C:\PapeleriaPos-paquete\base -Respaldo 1 -Si`, el mismo que restaura un respaldo, en lugar de un bloque para pegar: espera a que el servicio suelte la base, aparta la vacía sin borrarla, revisa la copia, arranca y espera; si algo falla, deja todo como estaba. Ahora se niega si la base trae su `-wal` al lado (no terminó de escribirse). En la bitácora queda como un respaldo restaurado | Piloto alfa |
| Una clave corta en el registro y en el .zip (segunda revisión del PR #145, 2026-10-29) | Desde 8 letras o cifras se tacha donde aparezca; más corta, solo suelta (entre lo que no es letra ni número): una clave «1234» no destroza «B-012345», y en «password=1234;» sí se tacha. Lo mismo en `juntar-datos-piloto.ps1` | Piloto alfa |
| `Cajero` en el piloto y la carpeta del paquete (segunda revisión del PR #145, 2026-10-29) | `Cajero`: el número en eleventa del dueño, que ahora dice la importación al terminar. El paquete y las herramientas se descomprimen en `C:\PapeleriaPos-paquete`, siempre la misma, nunca en la carpeta de la cuenta (como administrador puede ser otra), y salen del mismo commit | Piloto alfa |
| ¿Qué cede la barra de arriba cuando no cabe? (2026-10-25: a 1366×697 la del dueño medía 1575 px y cortaba el total) | Nunca la caja, los nombres de las pestañas ni quien vende. Primero los chips informativos, que se quedan en su punto, su ícono o una palabra con su cuenta: con 5 pestañas o más, o con un aviso, «Servicio aquí» o «Conectada a la principal» y «Tickets» o «Ticket en pantalla» quedan en su punto o su ícono; con 6 o más (encargado y dueño), o con un aviso, «Impresiones por cobrar 4» queda en «Impresiones 4» y la temporada sin «Ctrl+M». Luego las teclas de las pestañas (F1, F3 y F4 siguen sirviendo): con 5 pestañas o más y un aviso, o con 6 o más en una pantalla de menos de 1366, las pestañas van sin tecla y más juntas. Al final los avisos («Sin internet», «Sin la principal», «Red lenta», «Subiendo…», lo que no salió de la impresora, eleventa), que se cortan con «…» desde el final: lo que importa va adelante («Tickets · no salió…»). Si aun así falta lugar, se encoge solo, en ese orden: primero el nombre de la temporada (hasta su reloj), luego los informativos (hasta su punto, su ícono o la cuenta de las impresiones) y al final los avisos. Lo que no se ve queda en su `title` y su `aria-label`, y tocar un chip hace lo mismo que antes. En una pantalla de menos de 1366, todos van compactos | Barra de arriba (`caja.css`, `.vn-chips`) |
| Un usuario que eleventa da de baja y después vuelve a dar de alta (2026-10-25) | La baja llega sola con la lectura; la vuelta, no: la regresa el dueño en «Usuarios y permisos». Así un PIN de antes no vuelve a entrar sin que lo vea, ni se le regresa la entrada a quien el dueño dio de baja aquí. Si el dueño lo regresa aquí mientras en eleventa sigue de baja, la siguiente lectura (a los 5 minutos) lo vuelve a dar de baja: primero se le da de alta en eleventa. Nunca se da de baja al único de su sucursal que da los PIN y los permisos (se queda, con un aviso); desde la revisión del PR #144 se cuenta al guardar, con el candado de escritura de «Usuarios y permisos». `ACTIVO` vacío cuenta como activo (en la tienda, uno así vendió en 2025); '0', 'f', 'F', 'n' y 'N' son dado de baja | Usuarios de eleventa |
| Uno dado de alta aquí que se llama igual que uno de eleventa (2026-10-25; con la revisión del PR #144, 2026-10-28) | Se liga a él, con su PIN y sus permisos, en lugar de salir dos fichas de la misma persona, pero solo si se cumple todo: está activo, no es la primera cuenta, no tiene «Usuarios y permisos», no tiene número de eleventa, y el nombre (sin acentos ni mayúsculas) es de uno solo aquí y de uno solo en eleventa. Si no, el de eleventa llega con su propia ficha, sin PIN, y el dueño los junta a mano si son la misma persona. Así no se liga a la cuenta de alguien que se fue (con su PIN de antes) ni al dueño con un cajero que se llama como él. Desde ahí lo suyo va a eleventa a su nombre. Dos de eleventa que se llaman igual salen como «Ana» y «Ana (ana2)» | Usuarios de eleventa |
| `--duenio` en una base que ya tiene dueño (2026-10-25) | Solo puede ser el mismo, y no hace nada: los permisos se cambian en «Usuarios y permisos» y un PIN olvidado se pone con `pin-usuario`. Así la línea de comandos no le da todos los permisos a nadie más cuando ya hay quien los da | Importación |
| Lo de la caja 2 en un turno de eleventa de otro cajero (2026-10-25) | Va de todos modos a nombre de quien lo hizo, como lo decidió el dueño, sin tocar el turno, y lo dicen el registro del servicio y la caja 2, en el chip «Eleventa» (revisión del PR #144: el registro nadie lo lee en la tienda), hasta que algo quede en el turno de quien lo hizo. Eleventa nunca lo hace (0 de 39,816 ventas: al entrar otro usuario cierra el turno y abre otro); pasa si en la caja 2 eleventa está abierto con otro usuario, y la guía pide entrar con el de quien vende. La otra opción, a nombre del cajero del turno, es lo que haría eleventa, pero borraría quién vendió | Puente |
| observar-eleventa leía la tabla de usuarios completa, con las claves (2026-10-25; con la revisión del PR #144, 2026-10-28) | Ya no lee `CLAVE` ni `PERMISOS`: sus comparaciones se guardan en archivos de texto, y una clave nueva o cambiada habría salido ahí. Tampoco, en ninguna tabla, una columna cuyo nombre parezca secreto (lleva CLAVE, CONTRASE, PASS, PWD, LLAVE, SECRET, TOKEN, PFX o KEY): ni su valor ni su huella. En la tienda son la clave y la llave privada del certificado de facturación (`FACTURACION_CERTIFICADOS`) y, de paso, unas claves del SAT que no son secretas: mejor de más que de menos | observar-eleventa |
| Lo que oye quien escribe un usuario dado de baja o sin PIN (revisión del PR #144, 2026-10-28) | Lo mismo que con un usuario que no existe, «Usuario o PIN incorrecto.», y se le trata igual que a ese, también en los intentos: en el celular, al dar de alta una caja (abierto en la red, sin la llave de una caja) y donde todavía se escribe el usuario, también sin conexión. Así, escribiendo usuarios al azar no se sabe quién es de la tienda. Su ficha en la caja sigue diciendo «sin PIN» y, al tocarla, que le pida su PIN al dueño | Entrada |
| `importar-eleventa --servidor` con la base en uso (2026-10-28) | No se acepta: una ruta que termina en `PDVDATA.FDB` (o el alias `PDVDATA`) se rehúsa, sin una opción para forzarlo (`--es-copia`). La importación lee todo el historial, y eso se lee de una copia con otro nombre (la del ensayo, `PDVDATA-ENSAYO.FDB`); una copia que se llame igual se renombra. Lee en una sola transacción de solo lectura | Importación |
| `pin-usuario` desde el programa del servicio con una base que no está al día (2026-10-28) | No hace nada y pide arrancar el servicio, que la pone al día con su respaldo: así no se adelanta a lo que hace el servicio al arrancar. Usa la base de la configuración del servicio; con otra base, el de las herramientas (`--base`), que se queda | Usuarios |
| ¿Dónde vive el cliente de Control Print? (2026-10-25) | En el núcleo del módulo de impresión (`PapeleriaPos.Impresiones/ControlPrint`), sin dependencias nuevas: lo usarán el servicio y la caja para la cola de Control Print en la caja 2. `recopilar-control-print` vive en `PapeleriaPos.Impresiones.Datos` (escribe su SQLite) y en las herramientas solo el teclado y Ctrl+C. Solo lee: GET y la búsqueda de trabajos, y el cliente rechaza lo demás antes de mandarlo (el dueño: el POS nunca le escribe a Control Print) | [Control Print](impresion.md#cómo-lee-el-pos-a-control-print) |
| ¿Cómo sale el POS en Control Print? (2026-10-25) | Como «CAJA2 (POS)» (el nombre de la PC y «(POS)»), con la versión del POS (`X-CP-Device` y `X-CP-Version`), en Ajustes → Red, entre las PC conectadas: así no se confunde con una PC que tenga Control Print «Conectada» | Control Print |
| El reporte de Control Print y «cada quien ve sus trabajos» (2026-10-25) | El reporte (`api/report`) no se lee: pide la sesión del administrador y el POS no inicia sesión; la búsqueda trae los mismos campos. Si Control Print está en «cada quien ve sus trabajos», sin sesión solo se ven los del invitado: `recopilar-control-print` lo avisa en pantalla y en su README | Control Print |
| ¿Qué se guarda de los usuarios y de la configuración de Control Print? (2026-10-25; más amplio el 2026-10-28, revisión del PR #143) | De los usuarios, número, nombre, perfil y si está activo, nada más (aunque el servidor mande más). De la configuración (costos, ajustes y calibración), su JSON sin lo que parezca un secreto: por el nombre del campo (contraseña o «pass», secreto, token, hash, credencial, privado, el código de conexión, un certificado «pfx», una cadena de conexión, PIN y cualquier «…Key» compuesto; no la `Key` sola de cada papel) y por el valor: un texto que lleve el código de conexión, escrito como sea, se llame como se llame. Hoy no manda ninguno. Tampoco se guarda el código en lo de un trabajo (una nota, un campo nuevo): ese texto queda vacío | `recopilar-control-print` |
| Volver a correr `recopilar-control-print` el mismo día (2026-10-25) | Si la de ese día no terminó (Ctrl+C, sin red), sigue en la misma carpeta y hasta la misma hora que la primera vez; si terminó, la nueva va en «fecha-2» y no se pisa nada. Lee mes por mes, de 50 en 50 trabajos (la cuarta parte de lo que pide Control Print, porque cada uno trae su desglose), una página por transacción; si Control Print no contesta, reintenta tres veces (2, 5 y 10 s). Las miniaturas, solo con `--miniaturas` (una petición por trabajo) | `recopilar-control-print` |
| ¿Cómo llega a la caja 2? (2026-10-25) | Las herramientas en un solo `.exe` con .NET adentro (unos 55 MB, sin los `.pdb`), aparte del paquete de la caja y del servicio, con `scripts\recopilar-control-print.cmd`, que busca Control Print en `PRINCIPAL`. Las arma un flujo propio, a mano («Herramientas para la tienda», en Linux) o cualquier PC con el SDK; no un paso de `prueba.yml` ni de `armar-paquete.ps1`: cambiar esos arma el instalador de prueba en el PR, y el instalador se arma solo cuando el dueño lo pide | [En la caja 2](impresion.md#en-la-caja-2) |
| Los costos de Control Print para lo que imprima la caja 2 (2026-10-25) | Tipados (`CostSettings`, los del módulo) y en memoria: se vuelven a leer cuando Control Print avisa que cambió su configuración, cada 5 minutos o cuando se pide; si no contesta, se usan los de antes y se dice | Control Print (siguiente encargo) |
| El resumen del último día en `recopilar-control-print`, si no había terminado (2026-10-28, revisión del PR #143) | Todo llega hasta la hora de corte, como los trabajos. Las caras se le piden a Control Print hasta esa hora (`api/jobs/sides` acepta la hora); su resumen es solo de días enteros (`api/summary?day=`), así que el de ese día se calcula de los trabajos guardados como lo calcula él (su `SummaryFor`) y queda con `calculado = 1` y dicho en el README. Dejar fuera ese día era la otra opción: se perdía justo el día que se recopila, y el resumen dejaba de cubrir lo que hay en `trabajos` | `recopilar-control-print` |
| Un trabajo que llega tarde a un mes ya leído (2026-10-28, revisión del PR #143) | Al final se compara cada mes con lo que cuenta Control Print (una búsqueda de uno por mes); el que no cuadra se vuelve a leer una vez, con el resumen y las caras de sus días. Si aun así no cuadra (siguen llegando o se borró uno), el README no dice «Completa»: dice cuántos faltan o sobran, en qué mes y que hay que volver a correrlo | `recopilar-control-print` |
| ¿Qué tarjetas de Control Print salen en la caja 2? (2026-10-28; revisión del PR #146, 2026-10-29) | Las «por cobrar» de hoy y de ayer (`ControlPrint:Dias`, 2), las más nuevas primero, en lotes como en Control Print (a 2 minutos o menos). Se leen todas las de esos días (hasta 2,000), se quita lo que ya se cobró aquí (allá sigue «por cobrar») y de lo que queda salen hasta 200: lo cobrado aquí no ocupa el lugar de lo que falta. Lo de antes que siga por cobrar allá ya no sale aquí (allá sí). Si Control Print no contesta, ninguna: no se podrían revisar al cobrar | [Tarjetas de Control Print](impresion.md#control-print-en-la-caja-2-sus-tarjetas-y-la-cola-de-la-caja-2) |
| ¿Tocar una tarjeta la cobra o la elige? (2026-10-28) | La elige (y «Elegir N» elige el lote); «Agregar al ticket» las pone en la línea de impresiones, como el F2 de antes: así se juntan las de un cliente sin abrir F2 dos veces | F2 |
| ¿Cómo va la línea de impresiones? (2026-10-28; revisión del PR #146, 2026-10-29) | Dos: las impresiones, con las dos fuentes, y aparte las copias del panel de la impresora («Copias»). Con trabajos de Control Print (o en el piloto) dicen cuáles: «Impresión #1234», «Impresiones #1234, #1235 y 1 de CAJA2», «Copias #1240»; los números seguidos se juntan («#1234–#1240») y lo que no cabe en sus 120 letras termina en «y N más» (la caja guarda la lista completa). En el piloto van como IMP y COP: la cantidad es el monto entre su precio ($10) y el importe, el monto exacto; en eleventa el renglón lleva ese nombre (así se ve qué trabajo de Control Print se cobró en la caja 2) y, si en el ticket también se vendió IMP o COP a mano, va en el mismo renglón, como lo junta eleventa. Si el catálogo no sabe cuál es IMP o COP en eleventa, el puente lo busca allá por su código | Venta y puente |
| Las copias del panel, en el piloto (2026-10-28; cambió con la revisión del PR #146, 2026-10-29) | Como COP «Copias» (`Eleventa:ProductoCopias`), en su propia línea, y no como IMP: las de Control Print de su tipo «copias en el panel» y las registradas en F2. Así las separa la tienda: en la copia de su base, COP está en el departamento 2 «papelería» con costo de $1 e IMP en el 13 «Impresiones» con costo de $2, y 49 tickets de los últimos 3 meses llevan las dos. Fuera del piloto también van en su línea («Copias»), como una pieza por el monto. Devolver completa una de las dos líneas solo vuelve a ofrecer lo suyo; con una sola línea de impresiones (las ventas de antes, cuando las copias iban en la misma), devolverla suelta todo lo que se cobró con ella | Venta y puente |
| ¿Se devuelve una parte de la línea de impresiones? (2026-10-28) | No: completa (la ventana de devolver solo ofrece «Completa»), y sus trabajos vuelven a estar por cobrar (los de Control Print, a salir en F2); si el cliente se queda con alguno, se vuelve a cobrar. Una parte devuelta en eleventa (allá sí se puede) llega con la lectura como dinero que se le regresó y las impresiones siguen cobradas; solo con la línea completa se sueltan | Devoluciones |
| ¿Y si Control Print no contesta justo al cobrar? (2026-10-28; cambió con las revisiones del PR #146, 2026-10-29) | Lo que sí contestó a tiempo cuenta tal cual: lo cobrado allá, lo no vendido o con otro precio no se cobra, ni siquiera «sin revisar». Una tarjeta sin respuesta se cobra con lo último que se leyó de ella si es de hace 10 minutos o menos (a ese precio) y queda «sin revisar»: cuando Control Print vuelve a contestar se revisa (si allá ya estaba cobrada, se avisa como cobrada dos veces). Si es de antes, no se cobra: sale del ticket con «Control Print no contesta: cóbrala cuando conteste». Nunca «a mano con IMP»: eso no la ligaba a su trabajo, su tarjeta volvía a salir y se cobraba otra vez | Cobro |
| ¿Se le escribe a Control Print lo que se cobra en la caja 2? (2026-10-29) | **Decisión del dueño (2026-10-29), no por revisar: «Solo los lee».** El POS nunca le escribe, así que el riesgo se queda: lo cobrado en la caja 2 sigue «por cobrar» en Control Print y en la caja principal se puede volver a cobrar, por ejemplo en un lote suyo («Cobrar 3 · $X») que junte lo de otro cliente. Se detecta después y se avisa: cuando un trabajo cobrado aquí deja de estar por cobrar allá, se lee, y si allá también se cobró, F2, el chip de arriba, los avisos del dueño y el registro del servicio dicen qué trabajo, en qué venta de aquí y quién lo cobró allá (se queda guardado, también después de reiniciar). Un lote de Control Print se nota en unos segundos; el «Cobrar» de una sola tarjeta (Control Print 1.12 no lo avisa a sus PC), en unos 20 s; días después, en unos 15 minutos (hasta 30 días). En la caja principal, antes de cobrar en Control Print, se mira el aviso o la venta de la caja 2 | Cobro y avisos |
| Cada cuánto se relee la cola aunque Control Print no avise (segunda revisión del PR #146, 2026-10-29) | Cada 20 s (dos esperas de cambios), en tiempo de la PC: una búsqueda indexada de lo que sigue por cobrar en los días que se ven, sin miniaturas (unos 1.3 KB por trabajo, casi siempre una sola página). Es lo que hace notar el «Cobrar» de una sola tarjeta, que Control Print no avisa, y de paso F2 deja de ofrecer lo que ya se cobró allá. Más seguido pesaría en la caja 2 sin ganar mucho; menos, tardaría en avisar | Cola de Control Print |
| Lo cobrado aquí de días atrás (segunda revisión del PR #146, 2026-10-29) | Se sigue revisando hasta 30 días: cada 15 minutos (en la hora del servicio) una búsqueda de lo que sigue por cobrar desde entonces hasta los días que se ven; lo que dejó de estarlo se lee y, si allá se cobró, se avisa. Lo que allá se cancela, se marca no vendido o se borra queda revisado y no se busca más | Cola de Control Print |
| El aviso al dueño de lo cobrado dos veces (segunda revisión del PR #146, 2026-10-29) | Con su propio tipo, «Impresión cobrada dos veces» (antes iba con los de la impresora y se apagaba con ellos): es dinero. Se puede apagar aparte en los avisos, como los demás salvo el de la base dañada | Avisos |
| ¿Cuánto espera el cobro a Control Print? (revisión del PR #146, 2026-10-29) | Medio segundo en total, todas las tarjetas a la vez y sin miniaturas (una búsqueda por la hora en que las vio, indexada allá). La caja espera el cobro 2.5 s: 2 del folio de eleventa y medio para la red y la base; lo que tarde Control Print se le quita a la espera de eleventa, así que por él el cobro nunca pasa de ese plazo. Pasado eso, «no contesta» y F2 deja de ofrecer sus tarjetas; sin aviso de cambios, la cola lo nota en unos 13 s (antes, hasta 40). En el piloto, el renglón de cada cobro en el registro del servicio («Cobro con eleventa») dice también lo que tardó esa revisión, y lo que esperó a eleventa ya sin ella (al juntar con el PR #145, 2026-10-29) | Cobro |
| Una tarjeta con «Revisar hojas» (revisión del PR #146, 2026-10-29) | No se cobra en la caja 2: aquí solo se cobraría completa y el cliente pagaría hojas que no salieron. La tarjeta sale apagada y dice que se resuelve en la caja principal («cobrar lo que salió» o «no vendida»); después sale para cobrarse, con su precio | F2 y cobro |
| Los costos de fábrica de Control Print (revisión del PR #146, 2026-10-29) | Un Control Print reinstalado arranca con ellos: no se usan (ni reemplazan los de la sucursal ni ponen precio a lo de la caja 2) y se avisa en `/api/controlprint` y en el registro. Se reconocen por ser iguales a los de fábrica de su versión 1.12. Además, los costos que se reemplazan se quedan en su historial (`HistorialCostosImpresion`), con su fecha y de dónde vinieron los nuevos: nada se pierde, ni la calibración | Costos |
| ¿Dónde queda la huella de Control Print fijada en el primer saludo? (2026-10-28) | Junto a la base, en `pos.controlprint` (como `pos.llave`): la huella, el nombre de la PC y la versión, nunca el código. Si Control Print se reinstala, se borra (o se pone la nueva en `ControlPrint:Huella`) | Configuración |
| ¿El script pide el código dos veces? (2026-10-28) | Una, sin que se vea (son 16 letras y números que se copian de Ajustes → Red): lo comprueba el saludo de Control Print al reiniciar el servicio, y si no coincide, se dice y se corre otra vez | `poner-codigo-controlprint.ps1` |
| Los costos de Control Print, además de en memoria (2026-10-28) | Cuando cambian, quedan como los de cada sucursal del servicio (hoy, una): con ellos se cobran también las copias del panel y se cotiza, y si al arrancar Control Print no contesta, se cobra con los últimos que dio | Costos |
| Lo que la caja 2 recuerda que cobró de Control Print (2026-10-28) | Con su historia: lo soltado (cancelación o devolución) se queda con su hora y no cuenta. Un trabajo se reconoce por su número y la hora en que lo vio Control Print (uno reinstalado vuelve a empezar los números); el mismo no queda cobrado dos veces a la vez (un índice único) | Memoria local |
| Ligero para la caja 2 (2026-10-28) | Con F2 abierto, cada 5 s se pregunta cuántas hay (sin las listas) y solo se vuelve a leer y a pintar lo que cambió; el chip de arriba cuenta sin leer las miniaturas; las de Control Print se piden al mostrarse, de una en una, y se guardan (300 en el servicio, 400 en la caja) | F2 |
| Los avisos del agente de impresión (2026-10-28) | Al registro de la caja (lo que se repite, una vez y luego contado). Avisa también si la cola tiene apagadas las «características de impresión avanzadas» (los trabajos quedan en RAW: solo se estima por páginas) o si es una compartida desde otra PC | Agente de impresión |
| El lector por puerto COM de la caja 2 (piloto alfa, 2026-10-25): ¿a dónde va cada código? | Como un escaneo del teclado, donde está el cursor y por el mismo camino que una ráfaga del lector reconocida (caja.js, `escaneoExterno`): en el cuadro de captura, a la venta (con «3*» delante son tres; lo seleccionado se reemplaza); en el cobro, al ticket, nunca como dinero; con Ins «Varios» o el mostrador, es el código; en los campos de números de «Agregar inventario», el siguiente producto. Lo que llega por el puerto siempre es del lector, aunque sea corto (en «Pagó con», «45» es un producto). En los campos para códigos (las búsquedas, el verificador, el folio de una devolución, el código de un producto en su ficha y en la nota del proveedor, el mostrador al acomodar, los precios de varios) se escribe y se le da su Enter. En cualquier otro campo (un precio, una cantidad, un motivo, un PIN, «Efectivo contado» del corte) no se escribe nada y arriba se dice un momento: ahí el lector de teclado escribiría y su Enter haría lo de ese campo. Con el cursor fuera de un campo: en la venta, al cuadro de captura (con el teclado se perdía y su Enter oprimía el botón con el cursor); en una página, a su búsqueda; en un panel o una ventana, a su único campo para códigos. Con una ventana o un panel abierto, solo lo suyo: nunca el campo de la página que quedó detrás (revisión del PR #142), tampoco «Pagó con» ni los números de «Agregar inventario» (segunda revisión: el código se iba al ticket o a la página de atrás). Sin pegarse a lo que tenía: en un campo de un código lo reemplaza (con una cantidad delante, «12*», esa se queda); en los códigos de la ficha, separados por espacio, se agrega con su espacio. Lo que se leyó con la ventana de la caja detrás de otra (eleventa al frente, un aviso de la caja; cuenta cuándo se leyó, no cuándo se entrega) o sin la venta (la entrada con el PIN, abrir el turno), no se usa y se anota | Caja (`caja.js`, `EntregaDelLector`) |
| Cobrar, poner en espera (F6) o escribir «5*» mientras lo que leyó el puerto todavía va en camino a la venta (revisión del PR #142) | Se espera, como el escaneo del teclado que va en camino: el cobro, F6, «5*» y las demás teclas que actúan sobre lo último escaneado (+, −, ↑, ↓, Supr, F11, Ctrl+E, Ctrl+D, los rápidos, los botones de cada renglón) esperan a que la venta reciba lo que el puerto ya leyó, también un código a medias (lo larguísimo que se está tirando no: no va a ser un código). caja.js dice cuándo la recibió, ya formado en su cola (también al cerrar el mostrador o el abono para agregarlo: su lugar se toma antes, como en «Varios»). Si llega mientras se cobra, no se cobra todavía y la caja dice «Llegó lo último que escaneaste…», como con el teclado; se vuelve a cobrar con todo. La espera tiene plazo, 2 s: si la página se volvió a cargar a media entrega, se anota, se sigue y arriba se dice un momento «El lector tardó: revisa que esté todo en el ticket» (sin preguntar nada: F12 ya confirma); lo que nadie confirma en 3 s ya no se espera | Caja (`LectorPorPuerto.EsperarLoLeidoAsync`, `CapturaCodigo`) |
| La tecla que se oprimió antes de escanear (2026-10-28, segunda revisión del PR #142) | No espera lo que se escaneó después de ella: es del siguiente paso, como con el lector de teclado. Antes, con la pantalla ocupada, F6, el cobro o «5*» se llevaban el primer producto del siguiente cliente (el cobro decía «Llegó lo último…» y, si se volvía a cobrar, este cliente pagaba lo del siguiente). caja.js manda la hora de la PC de cada tecla (cuándo se oprimió, aunque la página la atienda después; el Enter de «Pagó con» también va por ahí) y el lector la del primer byte de cada código: la tecla espera solo lo que empezó a llegar antes de ella, con 50 ms de holgura (el lector da los bytes un poco después de que llegan, y nadie escanea el siguiente producto tan rápido). Un clic o un botón no trae hora: espera todo lo que el puerto ya leyó, como antes | Caja (`caja.js`, `LectorPorPuerto.Holgura`) |
| El lector por puerto ocupado (eleventa abierto en la caja 2) o desconectado (2026-10-25) | Nunca detiene la caja: un chip arriba, solo mientras hay problema («Lector ocupado: ¿eleventa abierto?», «Lector sin conectar», «Lector con error»; como los demás avisos de la barra, completo en su `aria-label` y la explicación en su `title`), sin ventanas que tapen la venta. Se vuelve a intentar cada 3 s, sin gastar (la PC de la caja 2 es modesta); en el registro de la caja, una línea por cada cambio, no por intento. «Lector» mal escrito en `caja.json` no impide abrir la caja: lo dice el chip. Para convivir con eleventa, `"SoloAlFrente": true` suelta el puerto mientras la caja no está al frente: viene apagado hasta ver en el ensayo qué hace eleventa con el puerto ([guía](pruebas-en-tienda.md#el-lector-de-la-caja-2-por-puerto-com-piloto-alfa)) | Caja (`LectorPorPuerto`, barra de arriba) |
| Con qué termina cada código del lector por puerto, y qué se descarta (2026-10-25) | Por omisión, 9600 8N1 (con DTR y RTS, que algunos lectores USB en modo COM necesitan) y el código termina con CR, LF o CRLF (también un tabulador o un ETX) o con una pausa de 100 ms si no manda nada. Con `"Fin"` puesto, lo que llegue sin ese fin se descarta (un código a medias nunca entra a la venta). La pausa solo cuenta con el puerto de verdad sin nada en ese tiempo, no con lo que tardó la caja en leerlo, y no baja de 50 ms (revisión del PR #142: un código no se parte en dos). Lo que no puede ser un código (caracteres de control o fuera de ASCII, más de 64 caracteres, más de 256 bytes sin fin: el puerto a otra velocidad, ruido al conectar, un QR largo) se descarta entero, hasta su fin: nada de su cola entra. En el registro, de lo descartado solo su largo y por qué, no lo que traía | Caja (`DecodificadorLector`) |
| El lector de teclado en un número que se guarda con Enter (2026-10-28, al revisar el lector por puerto) | En lo contado del conteo del día y de la temporada, y en el monto de una entrada o salida de efectivo (F7, F8), su ráfaga se quita y su Enter no guarda, como en «Pagó con»; se dice arriba. Antes se guardaba un conteo, o una entrada de efectivo, de 7,501,234,567,890. A mano, o con menos de 4 caracteres, sigue siendo un número. Desde el 2026-11-09 (decidido, por revisar; en «Recomendaciones») también el precio de Ctrl+E, «Cuánto» de Ctrl+D, el artículo común, la alta rápida, las compras, los precios de la temporada, las promociones y «Cambiar precios»; el fondo al abrir el turno, que no tiene caja.js, con corte.js como «Efectivo contado» | Caja (`caja.js`, `data-numero`; `corte.js`, `DineroSinLector`) |
| «Buscar por nombre» (compras, mermas, etiquetas, los rápidos) con Enter antes de que acabe la búsqueda (2026-10-28) | Enter elige de lo que está escrito, nunca de la lista de lo de antes: busca ya lo escrito y elige el primero (un código idéntico va primero). Antes el lector escribía y daba su Enter antes de que acabara la búsqueda, y se elegía un producto de lo que se había escrito antes | Productos e inventario (`BuscarProducto`) |
| ¿Cómo está hecho el instalador? (2026-10-31, decidido, por revisar) | Inno Setup solo pregunta y pasa las respuestas; el trabajo lo hacen los scripts de siempre (`instalar-servicio.ps1`, `instalar-caja.ps1`, `actualizar.ps1`), a través de `instalar-pc.ps1`, y `servicio.json` y `caja.json` los lee y los escribe un ayudante en C# (`PapeleriaPos.Instalacion.exe`, un solo .exe recortado de 15 MB que el instalador lleva adentro), porque es lo único que se puede probar en Linux. El paquete pasa por la carpeta temporal y los scripts lo ponen en Archivos de programa, como a mano | Instalador ([instalacion.md](instalacion.md)) |
| ¿Qué pasa con los comentarios de `servicio.json`? (2026-10-31, decidido, por revisar) | Se quedan: solo se cambia el valor de lo que cambió, lo nuevo va al final de su sección y lo que se quita se va con su renglón (y sus comentarios de adentro). Si nada cambió, no se toca ni un byte. El de antes queda en `servicio.json.anterior` (y `caja.json.anterior`). Si no se pudiera cambiar por partes, se escribe entero con un comentario arriba que lo dice. Un archivo mal escrito detiene el instalador antes de empezar | Instalador ([instalacion.md](instalacion.md)) |
| Las páginas de una PC que ya tiene el POS (2026-10-31, decidido, por revisar) | Empiezan con lo que tiene, exactamente: a una sección que ya está no se le ponen los valores de siempre (la carpeta de respaldos, el gbak, `Puerto`, `Escribir`), para que una actualización sin cambios no escriba nada. Si el ayudante no puede leer la PC (por ejemplo, el antivirus lo detiene), el instalador no sigue | Instalador ([instalacion.md](instalacion.md)) |
| eleventa en el instalador (2026-10-31, decidido, por revisar) | «Sí» pone `Activo` en true; `Escribir` va en false solo en una sección nueva y nunca se prende; si el dueño ya lo prendió, se queda. «No» nunca apaga un puente prendido (la opción no se puede elegir): se apaga con el instructivo, revisando antes lo pendiente. El número de la caja y el del cajero son opcionales (el del cajero lo dice `importar-eleventa`, que va después). La IP sale del `pdventa.ini` de eleventa de esa PC si la tiene (solo se lee). Los respaldos de eleventa nunca en OneDrive | Instalador ([instalacion.md](instalacion.md)) |
| Control Print «No» en una PC que lo tenía (2026-10-31, decidido, por revisar) | Se quitan su sección de `servicio.json` y su código, como «Para quitarlo» del instructivo (solo lee, así que no hay nada pendiente). La clave de eleventa, en cambio, se queda aunque se conteste «No» | Instalador ([instalacion.md](instalacion.md)) |
| La clave y el código vacíos (2026-10-31, decidido, por revisar) | Vacíos se quedan los que tiene el servicio. Sin preguntar se toman de las variables de entorno del instalador (`PAPELERIAPOS_CLAVE_ELEVENTA`, `PAPELERIAPOS_CODIGO_CONTROLPRINT`); con el asistente a la vista, no. Van de su casilla al valor `Environment` del servicio, sin tocar las demás variables; nunca a un archivo, una línea de órdenes ni un registro. El instalador los revisa con `poner-clave-eleventa.ps1` y `poner-codigo-controlprint.ps1 -SoloRevisar` (sin pasarles nada) y reinicia el servicio una sola vez | Instalador ([instalacion.md](instalacion.md)) |
| ¿Qué se puede cambiar de lo que es una PC? (2026-10-31, decidido, por revisar) | De «Caja principal» a «La única caja» y al revés, sí (cambian `Instalacion:UnaSolaCaja` y el 5081). A «Otra caja» no, si tiene el servicio (ahí vive la base). Una «Otra caja» dada de alta con otra PC sigue siendo «Otra caja» (su alta es de la otra); para cambiarla, a mano. En una PC nueva no viene ninguna elegida: hay que escoger (sin preguntar, `/ROL` hace falta). **Cambió el 2026-11-11:** una PC con el servicio sí pasa a «Otra caja», pero solo como final de una mudanza de su base a otra PC ([la mudanza](#2026-11-11-la-mudanza-de-la-base-dentro-del-instalador)) | Instalador ([instalacion.md](instalacion.md)) |
| «Otra caja» con una caja principal que no contesta (2026-10-31, decidido, por revisar) | Pregunta si seguir (sin preguntar, sigue y lo dice): la caja la busca ahí al abrirla. Sin IP, se queda la que ya tenía `caja.json`; en una nueva, `localhost`, y la caja la busca con «Buscar en la red» en su pantalla de alta | Instalador ([instalacion.md](instalacion.md)) |
| La caja abierta al instalar (2026-10-31, decidido, por revisar) | El asistente pide cerrarla y espera («Reintentar»), sin cerrarla a la fuerza: así no se pierde lo último de la venta ni pisa su configuración al cerrarse. Sin preguntar, `/CERRARCAJA=si` la cierra a la fuerza; sin eso no instala (sale con 7) | Instalador ([instalacion.md](instalacion.md)) |
| WebView2 (2026-10-31, decidido, por revisar) | Va adentro el instalador chico de Microsoft (el Evergreen Bootstrapper), descargado en el CI de su liga oficial y solo si viene firmado por Microsoft; necesita internet en la PC. Si no se puede, se dice y no detiene lo demás (la caja no abre hasta tenerlo) | Instalador ([instalacion.md](instalacion.md)) |
| ¿Cómo dice el instalador cómo quedó? (2026-10-31, decidido, por revisar; cambió con la revisión) | Una página «Cómo quedó» antes de la última, y para el CI el código de salida (0 todo bien; 7 no se cambió nada porque una respuesta no se puede usar o la caja está abierta; 10 instalado pero algo no contestó, no se pudo poner o la revisión no corrió; 11 no se instaló y lo de antes se queda; 12 «NO VENDAS EN ESTA CAJA»: no pudo regresar solo y el servicio quedó detenido, con su propio texto en «Cómo quedó», en la última página y en `resultado.txt`) y `C:\ProgramData\PapeleriaPos\instalador\resultado.txt`. El detalle, en `instalador-<fecha>.log` en esa carpeta (los últimos 10) | Instalador ([instalacion.md](instalacion.md)) |
| «Borrar también los datos» al desinstalar (2026-10-31, lo decidió quien coordina tras la revisión) | Borra `C:\ProgramData\PapeleriaPos` menos lo de eleventa que deja ahí el instructivo, que el instalador nunca borra: `respaldos-eleventa`, `firebird20` y `ensayo`, y la carpeta de respaldos de eleventa que diga `servicio.json` si está adentro. Los enlaces se quitan sin entrar en ellos (si la carpeta misma es un enlace, no se borra nada). La casilla dice «lo de eleventa se queda» y la segunda pregunta, qué se va y qué se queda. Se queda también el registro de la caja de cada cuenta de Windows. **Cambió el 2026-11-04:** al desinstalar se apaga «Conservar documentos impresos» y se quita lo ya impreso, porque sin la caja nadie quita esos documentos de clientes; si no se puede, lo dice y sigue. Sin marcarla, se quedan la base, los respaldos, `servicio.json` y lo de la caja; el servicio se va con sus variables (la clave y el código hay que escribirlos otra vez al reinstalar, y el diálogo lo dice) | Instalador ([instalacion.md](instalacion.md)) |
| «La única caja» y la búsqueda en la red (2026-10-31, decidido, por revisar) | El firewall abre el 5080 (los celulares) y no el 5081, como lo decidió quien repartió el trabajo; `instalar-servicio.ps1` ganó `-SinBuscarEnLaRed` para lo mismo a mano. Que el servicio tampoco conteste la búsqueda lo hace la caja («arranque»), no el instalador | Instalador ([instalacion.md](instalacion.md)) |
| Al terminar (2026-10-31, decidido, por revisar) | «Abrir la caja para terminar» viene siempre marcada; con eleventa, la página de eleventa y el instructivo dicen que la base con los usuarios de eleventa se arma antes con `importar-eleventa`. En la caja principal dice sus IP para las otras cajas. Solo el acceso del escritorio, como los scripts (sin uno en el menú Inicio) | Instalador ([instalacion.md](instalacion.md)) |
| Versiones (2026-10-31, decidido, por revisar) | No instala una versión anterior a la que tiene la PC (como `actualizar.ps1`); con la misma, solo cambia lo que se conteste distinto. El instalador sale en la misma corrida que el paquete (`prueba.yml`), con el mismo número | Instalador ([instalacion.md](instalacion.md)) |
| Las respuestas se revisan antes de cambiar nada (2026-10-31, decidido, por revisar; de la revisión) | «Instalar» le pide al ayudante revisar todas las respuestas como las va a usar, sin escribir (`revisar`); si una no se puede usar, lo dice y regresa a su página (sin preguntar: sale con 7). El asistente y el ayudante dejan pasar lo mismo: con eleventa «Sí», la caja o el cajero en 0 (como en la plantilla) es «falta» y `servicio.json` no cambia; el puerto COM de 1 a 255; las IP con su puerto de 1 a 65535, sin «..». Las dos pruebas de la revisión quedaron en el repositorio | Instalador ([instalacion.md](instalacion.md)) |
| Una segunda caja principal (2026-10-31, lo pidió quien coordina tras la revisión; detalles decididos, por revisar) | En una PC sin el POS, «Caja principal» o «La única caja» buscan antes en la red (la misma búsqueda de la caja). Si contesta una, se dice con su IP y su sucursal; el botón elegido es «No, volver» y para seguir hay que escoger «Sí, es otra tienda». Sin preguntar, solo queda en el registro. En una PC que ya tiene el POS no se busca | Instalador ([instalacion.md](instalacion.md)) |
| Una caja principal que no acepta otras (2026-10-31, decidido, por revisar) | En «Otra caja», si la que contesta dice `unaSolaCaja` o `tiendaNueva` (de la rama «arranque»; si no lo dice, no), se avisa con lo que hay que hacer y se pregunta si seguir (viene elegido «Sí»: la caja se da de alta cuando eso se arregle) | Instalador ([instalacion.md](instalacion.md)) |
| Dos instaladores a la vez (2026-10-31, decidido, por revisar) | No se dejan: `SetupMutex` (también entre cuentas de Windows) y, antes, un aviso sencillo de que ya se está corriendo; el desinstalador tampoco corre mientras tanto | Instalador ([instalacion.md](instalacion.md)) |
| Enlaces en los datos (2026-10-31, decidido, por revisar) | El ayudante, que corre como administrador, no escribe `servicio.json` ni `caja.json` (ni su `.nuevo` o su `.anterior`) si la carpeta, la de arriba o el archivo es un enlace: lo dice y no cambia nada. «Borrar también los datos» quita un enlace sin entrar en él | Instalador ([instalacion.md](instalacion.md)) |
| Sin preguntar es para el CI (2026-10-31, lo decidió quien coordina tras la revisión) | El instructivo lo dice así; las variables de entorno de los secretos se nombran para el CI, sin enseñar a escribir una clave en una consola (quedaría en el historial) | Instalador ([instalacion.md](instalacion.md)) |
| ¿Cómo se prueba en el CI? (2026-10-31, decidido, por revisar) | Un trabajo nuevo en `prueba.yml` lo instala sin preguntar en un Windows limpio: «Otra caja», «Caja principal» con eleventa y Control Print de mentiras en 127.0.0.1 y claves de mentiras, «La única caja», desinstalar, y una caja instalada con los scripts de un paquete 1.0.0 que se actualiza (para que sea una actualización de verdad, con su respaldo). Las IP de mentiras son de documentación (192.0.2.x): nada de la tienda. Con la revisión, también: otra copia corriendo (no empieza) y una respuesta que no se puede usar (sale con 7 sin cambiar nada) antes de todo, que la caja principal buscó antes en la red, y al desinstalar borrando, que lo de eleventa se queda y una junction no se sigue. Y en Linux, Inno Setup 6.7.1 bajo Wine compila el instalador antes de subirlo | Instalador ([instalacion.md](instalacion.md)) |
| La suite en «Instalador de prueba» (2026-10-31, lo pidió quien coordina) | En un PR, `prueba.yml` ya no corre la suite completa: ya la corre `pruebas.yml` en el mismo PR, y así cada vuelta del instalador en el CI tarda menos. A mano (`workflow_dispatch`) y con la etiqueta `prueba-*` sí la corre: el paquete y los instaladores que se llevan a la tienda siempre salen de una corrida probada | Instalador ([instalacion.md](instalacion.md)) |
| Trámites, decisiones 1 y 2 del estudio: ¿cuáles y cuándo? (2026-10-31) | La CURP ya (el dueño la pidió hoy: «de momento solo la CURP»); la cita de verificación y los del IMSS después, cada uno como una entrada más; CFE, acta, SAT, INFONAVIT y antecedentes, no | [Trámites](tramites.md#decisiones-para-el-dueño) |
| Trámites, decisión 3: ¿el cajero escribe o el POS llena la página? (2026-10-31) | El cajero escribe (o pega) en la página oficial; el POS nunca la llena, no da clic por él ni toca el captcha. La cola del pico con copiar y pegar, todavía no | [Trámites](tramites.md#la-curp-en-la-caja-2026-10-31) |
| Trámites, decisión 4: ¿qué incluye el precio? (2026-10-31; cambió con la revisión de servicios/curp, 2026-10-31) | La CURP con la primera copia (el trabajo «T-0042 · CURP», que el módulo de impresión no cobra otra vez); las copias de más, aparte («T-0042 · CURP · copias extra»): en la impresora que mide el agente salen en F2 al precio de la impresión; en otra impresora de la caja nada las cuenta, y la caja dice que se cobren a mano. Solo compartir, el mismo precio | Módulo de impresión (`TrabajosDeTramites`) y panel del trámite |
| Trámites, decisión 5: ¿con qué producto? (2026-10-31) | El de código «CURP», como en eleventa ($10); para los nuevos, uno por trámite | Venta |
| Trámites, decisión 6: ¿qué hace el rápido CURP (Alt+2)? (2026-10-31) | Abre el trámite, con «Solo cobrar» (vende lo del rápido, las 10 impresiones de hoy) para cuando el cliente trae su archivo. Con una cantidad antes («2» y Alt+2) cobra directo, como antes. El rápido se reconoce por su nombre («CURP») | Venta |
| Trámites, decisión 7: ¿cómo se comparte? (2026-10-31; cambió con la revisión de servicios/curp y con la segunda, 2026-10-31) | «Guardar en USB»: directo a la primera memoria USB, como `CURP.pdf` (si ya tiene uno, `CURP (2).pdf`), sin la ventana de «Guardar como», que dejaba guardarlo en las carpetas de la PC, y dice en cuál (su nombre y su letra, «KINGSTON (E:)»); sin memoria dice «Conecta la memoria USB…» y no cuenta como entregado. Una memoria que Windows ve como disco fijo no se reconoce (se ve en la tienda). «Copiar para WhatsApp» (el archivo en el portapapeles, como «CURP.pdf», fuera del historial de Windows, y se quita al terminar). Ni correo ni QR por Wi-Fi | Panel del trámite |
| Trámites, decisión 8: ¿cuándo se cobra? (2026-10-31) | Al entregar el documento (imprimirlo o compartirlo) por primera vez, una vez por trámite; sin documento (sin internet, el sitio caído, un PDF que no abre) no se cobra | Panel del trámite |
| Trámites, decisiones 9 a 11 (2026-10-31) | El aviso de privacidad en el mostrador, ya (falta que el dueño lo escriba: no es código). El correo de la tienda nunca en el IMSS. La tienda nunca teclea ni guarda contraseñas de clientes: el panel no guarda contraseñas ni autollenado | [Trámites](tramites.md#decisiones-para-el-dueño) |
| Trámites, decisión 12: ¿ligar la impresión por su nombre y sin miniatura? (2026-10-31; cambió con la revisión de servicios/curp y con la segunda, 2026-10-31) | Lo de los trámites se hizo hoy, chico, en el módulo (lo pedía la CURP), pero **no por el nombre**: el archivo de un cliente que se llamara «T-2026.pdf» salía gratis. La caja anota lo que manda a imprimir (`TrabajosDeTramites`) y su agente, en el mismo proceso, reconoce el trabajo por el nombre exacto y porque entró a la cola entre 1 minuto antes y 5 después; lo manda marcado (`TrabajoMedidoDto.Tramite`) y el servicio no adivina nada. Lo anotado se recuerda un día y se guarda en la base local de la caja (solo el nombre del trabajo, su folio y la hora): se reconoce aunque la hoja salga horas después (impresora apagada, sin papel, atascada) o tras reiniciar la caja; lo que salga después de un día va a F2 como cualquiera. La copia incluida queda «Incluida en su trámite» (estado nuevo, sin precio, con su costo; sin migración: los estados se guardan como texto); ninguna guarda miniatura, que el agente tampoco manda, y tampoco un trabajo sin marca que se llame exactamente como uno de un trámite («T-0042 · CURP»: ese se cobra en F2, pero sin guardar la CURP de nadie). Lo de los pedidos («P-») y las miniaturas de Control Print, con el agente del módulo | Módulo de impresión y caja |
| «Servicios»: ¿página o panel? (2026-10-31) | Un panel a la derecha, como el verificador: la lista de los trámites con su precio y cómo se abren; otra tecla lo deja. El trámite abierto es otro panel, con la página oficial en el lugar del ticket | Venta |
| `/servicios` y `/curp` en el buscador (2026-10-31; cambió con la revisión de servicios/curp, 2026-10-31) | Son acciones de «/» con su comando: escrito completo va primero y Enter la hace; «/» los enseña con su comando. Van al final de la lista y se filtran solo por su comando, así cada filtro corto sigue eligiendo lo de antes («/el», «Elegir cliente»; «/tra», «Mostrador y temporada») | Venta |
| ¿Qué cuenta como escaneo para no empezar un comando? (2026-10-31; cambió con las revisiones de servicios/curp, la última la tercera, 2026-10-31) | Lo del lector por puerto y el Enter que cierra una ráfaga del lector de teclado (4 caracteres o más a 50 ms o menos, como en el cobro). Un código que empieza con «/» es un código; con «/» escrito a mano antes, va solo lo leído y entra al ticket. Un código del lector de teclado de menos de 4 caracteres después de un «/» a mano se toma como lo escrito. Con una ventana o un panel abierto y el cursor en un botón, el Enter del lector no lo oprime: el código se dice arriba («no hay dónde escribirlo»), como con el lector por puerto. Solo en las listas de los paneles de «Servicios» y del trámite (la de impresoras), lo que se teclea no las cambia (ahí se escanea lo del siguiente cliente con el panel abierto); las demás listas (Descuento, Abonar, F2, la Configuración, Ventas del día, el historial de cortes) eligen al teclear, como siempre | caja.js |
| ¿La CURP sale en la búsqueda normal? (2026-10-31) | Sí: «Trámite: CURP en gob.mx/curp» arriba de los productos, con un clic (o `/curp`). ↑ ↓ y Enter siguen con los productos: «curp» y Enter agrega el producto CURP, como hoy | Venta |
| ¿Qué tan estricta es la lista de sitios del panel? (2026-10-31) | Se revisa lo que se navega (la página, sus marcos y sus ventanas nuevas): solo https a gob.mx, www.gob.mx y curp.gob.mx (y sus subdominios); los marcos, también al reCAPTCHA de Google. Lo que cada página carga para verse no se filtra (cambia sin avisar). Sin atajos del navegador, sin permisos y el clic derecho solo para editar | `Tramites`, `PanelDeTramitesDeWindows` |
| ¿Dónde vive el documento y cuándo se borra? (2026-10-31; cambió con las revisiones de servicios/curp, la última la tercera, 2026-10-31) | En `%LocalAppData%\PapeleriaPos\tramites\T-0042\T-0042.pdf`; se borra al terminar el trámite (Esc, F12 ya cobrado, cambiar de usuario, cerrar la caja) y lo que quede, al abrir la caja. Si el panel no termina de cerrarse (limpiar su perfil), la carpeta se borra igual a los 10 s y se anota; un trámite nuevo espera eso mismo, y el panel de antes se suelta como esté (es InPrivate) | `ArchivosDeTramites`, `TramiteEnCurso`, `PanelDeTramitesDeWindows` |
| El folio del trámite (2026-10-31) | T-0001, T-0002… por caja, guardado en su base local; en la caja del navegador, de la sesión (ahí no hay archivo ni trabajo de impresión) | `Contingencia` |
| ¿Cómo se imprime? (2026-10-31; cambió con las revisiones de servicios/curp, la última la tercera, 2026-10-31) | La impresora y las copias en el panel; Enter imprime. Primero, la que mide el agente (`ColaImpresion`), siempre: ni su nombre ni su driver la quitan; solo no si imprime en otra PC (la compartida, por su nombre o su puerto, o el escritorio remoto), donde la mediría Control Print. De las demás, solo las de esta PC por USB (o paralelo o serie) o por TCP/IP directo a la impresora; nunca las que no son una impresora o son del soporte remoto, por su puerto, por las palabras del nombre de la cola o por el nombre exacto de los drivers virtuales de Windows (XPS Document Writer, Print To PDF, OneNote, fax), nunca por un pedazo del driver: una láser con driver «…XPS» sí sale; ahí las copias de más se cobran a mano. Con WPF, para que el trabajo se llame «T-0042 · CURP», en un hilo aparte y a 200 dpi. Hasta 50 páginas: si el documento trae más, lo dice | `PanelDeTramitesDeWindows`, `ImpresorasParaTramites` |
| ¿El producto de la CURP se elige en Configuración? (2026-10-31) | No por ahora: pediría una columna nueva en la base, su API y la copia de la caja. Es el de código «CURP» (se cambia dándole ese código a otro producto en Productos, F3); si no hay ninguno, lo del rápido «CURP» | Venta |
| ¿Cuándo se deja el panel del trámite con otra tecla? (2026-10-31; cambió con las revisiones de servicios/curp, la última la cuarta, 2026-11-03) | Solo con la CURP ya en el ticket (o «Solo cobrar») y sin una hoja yendo a la impresora: F12 lo termina y va al cobro. Antes no, porque se perdería la página con lo escrito, la CURP entregada sin cobrar o la que se está imprimiendo: lo dice, y Esc lo cierra sin cobrar. Si se imprimió o compartió pero no entró al ticket, «Agregar la CURP al ticket» la vuelve a intentar sin imprimir otra vez | Venta |
| Abrir otra cosa mientras la CURP se imprime o ya se entregó sin cobrar (cuarta revisión de servicios/curp, 2026-11-03) | Nada que abra otra ventana lo termina: las pestañas «Corte» y «Configuración», los chips de arriba, los botones del ticket, otro trámite (Alt+2, «/curp»), Ctrl+U y «Cambiar de usuario». Dicen por qué, como F12 («La CURP se está imprimiendo: espera a que salga y entre al ticket…»), y el trámite se queda. Esc sigue con su regla (dos veces desde la página). Volver a cargar la pantalla o cerrar la caja no se puede detener: ahí la copia que salga después no se cobra y queda el aviso | Venta |
| «Abrir en el navegador» (2026-10-31; cambió con la revisión de servicios/curp y con la segunda, 2026-10-31) | Una ventana InPrivate de Edge, y el plan B del estudio: el PDF se descarga ahí y en la caja «Elegir el PDF descargado» (empieza en Descargas). La caja lo copia a la carpeta del trámite, lo revisa y sigue como en el panel: imprime con el nombre del folio y la primera copia incluida, y cobra una vez. **El original no se toca al elegirlo** (segunda revisión: uno de otro cliente elegido por error se perdía): se borra de Descargas al entregarlo (impreso o compartido), solo si está en la carpeta Descargas de Windows misma, solo ese archivo y sin la Papelera (ahí se quedaría la CURP). Al elegirlo la caja dice cuál va a borrar, y al borrarlo lo dice con su nombre; si no puede, que se borre a mano. De otra carpeta (Documentos, una subcarpeta, una memoria) nunca se borra, y lo dice. Esc antes de entregarlo lo deja donde estaba. Lo que no abre como PDF no se cobra ni se borra. En la caja de Windows ya no hay «Cobrar CURP» sin documento | Panel del trámite |
| Sin internet (2026-10-31; cambió con la revisión de servicios/curp, 2026-10-31) | No se revisa antes de abrir: se intenta, y si la página no carga el panel lo dice, con «Reintentar» (el cursor queda ahí: Enter lo intenta otra vez) y «Abrir en el navegador»; nada que cobrar | Panel del trámite |
| Esc y F12 con el cursor en la página oficial (revisión de servicios/curp; cambió con la segunda y la tercera, 2026-10-31) | F12 va a la caja, como si se oprimiera ahí: termina el trámite si la CURP ya está en el ticket y si no dice qué falta. Esc, primero a la página (cierra sus listas y sus avisos) y la caja enseña «Esc otra vez para terminar el trámite» en su propio renglón, que se va solo a los 2 s, sin tapar lo que decía el panel; la segunda antes de 2 s lo termina, como Esc en la caja | `PanelDeTramitesDeWindows`, `TramiteEnCurso`, venta |
| Los permisos y las ventanas que pide la página oficial (revisión de servicios/curp, 2026-10-31) | Solo «varias descargas seguidas» (sin él, el segundo PDF del mismo trámite podría no bajar; lo que baje igual lo atrapa la caja, solo si es un PDF); ningún otro. Una ventana nueva en blanco (sin dirección) no se abre | `PanelDeTramitesDeWindows` |
| Qué dice de la privacidad la caja del navegador (revisión de servicios/curp, 2026-10-31) | Las instrucciones de siempre y que el PDF se borra a mano de Descargas, pero no «Del cliente no se guarda nada»: esa caja no ve la otra pestaña. En la de Windows sí lo dice | Panel del trámite |
| Una copia que termina de imprimirse después de cerrar el trámite (tercera revisión de servicios/curp, 2026-10-31; cambió con la cuarta, 2026-11-03) | No se cobra: entraría al ticket que esté abierto, quizá de otro cliente; se anota y las copias de más ya no se mandan. El aviso («La CURP T-0042 terminó de imprimirse a las 17:05, después de cerrar el trámite: no se cobró. Si se entregó, cóbrala con Alt+2 › Solo cobrar») se queda en la venta hasta «Entendido»: otro mensaje o Esc no lo quitan. Se guarda en la base de la caja (solo el folio, el trámite y la hora), así que si la pantalla ya no estaba (se volvió a cargar) sale al abrir la venta. Uno por copia; después de «Entendido» no vuelve | `TramiteEnCurso`, `Contingencia`, venta |
| Lo recordado de lo impreso que no se puede leer (tercera revisión de servicios/curp, 2026-10-31) | Se empieza de cero y se anota una vez: la caja abre igual. Lo siguiente que se guarda lo reemplaza; una copia de antes que salga después se cobra en F2, sin su miniatura | `Contingencia`, caja de Windows |

### 2026-10-31: la instalación desde cero (la tienda nueva, «La única caja», los costos y «Terminar la instalación»)

El dueño (2026-10-31): «como estarás solo, si hay que tomar decisiones las tomas, y cuando vuelva te indicaré que me listes las
que tomaste». Todas son **decidido, por revisar** (2026-10-31):

| Pregunta | Decisión | Dónde |
|---|---|---|
| ¿Qué clave lleva la sucursal de una tienda nueva? | «M», se llame «Matriz» o «Sucursal 2»: es la única de su base y la que toman primero la lectura de eleventa y las herramientas, como la que deja `importar-eleventa` | Tienda nueva |
| ¿Cómo queda la cuenta del dueño? | La primera cuenta, con todos los permisos y en todas las sucursales de su base (sin sucursal, como el dueño de antes). Su usuario se propone de su nombre («Mario Álvarez» → «mario») y se puede cambiar: de 2 a 20 letras o números. El PIN, de 4 cifras, escrito dos veces | Tienda nueva |
| Al crear la tienda, ¿a la entrada o adentro? | Adentro: el dueño acaba de escribir su PIN dos veces, así que entra con la sesión que da el servicio, y la caja abre la Configuración en «Terminar la instalación», encima de productos e inventario (al cerrarla, ahí sigue; Ctrl+U va a la entrada) | Tienda nueva |
| ¿Cuándo es «tienda nueva»? | Sin sucursal y sin usuarios, las dos cosas: solo entonces se crea. Una base con usuarios pero sin sucursal no sale de ninguna instalación; en ella el servicio no crea la tienda | `/api/estado` |
| ¿Qué se propone en los tres pasos? | La sucursal «Matriz», el encabezado «PAPELERÍA», el pie «Gracias por su compra», y la caja «Caja 1» (la principal, sin letra desde 2026-11-22). Los textos de muestra de `appsettings.json` («Calle, número y colonia») ya no se proponen en una tienda nueva: se imprimirían tal cual | Tienda nueva |
| ¿La caja busca sola la caja principal la primera vez? | Sí: prueba la dirección que dejó el instalador en `caja.json` (`Servicio`) y, si contesta, pasa directo al usuario y el PIN (o a «Tienda nueva»). Si no contesta, como antes: se escribe o se busca. Al volver a dar de alta una PC (la quitaron, o la caja principal ya no la reconoce), como antes | Alta de la caja |
| En la PC del servicio, ¿y si la caja lo encontró por su IP («Buscar en la red»)? | La tienda se crea igual: si en esta PC contesta el mismo servicio (la misma base) por localhost, se sigue con ese; el servicio solo crea la tienda desde su misma PC | Tienda nueva |
| Con «La única caja», ¿y las cajas que ya estaban dadas de alta en otras PC? | Siguen: sus llaves sirven. Solo ya no se dan de alta nuevas; las que sobren se quitan en Configuración › Cajas | «La única caja» |
| Con el puente prendido y la base nueva, ¿qué hace la lectura de eleventa? | No le pregunta nada a eleventa hasta que haya tienda («Todavía no hay tienda en esta base…»); al crearla, se lee al momento y llena esa tienda: el catálogo, las existencias y los usuarios sin PIN | Lectura de eleventa |
| En una tienda nueva con el puente, ¿el dueño se liga a su usuario de eleventa? | No, como ya se decidió para la primera cuenta (revisión del PR #144: nunca se liga por su nombre): su usuario de eleventa llega aparte, sin PIN, y lo que el dueño haga va a eleventa a nombre de `Eleventa:Cajero`. Para el piloto en la caja 2 sigue `importar-eleventa --duenio`, que sí lo liga | Lectura de eleventa |
| ¿Quién ve y quién cambia los costos de las impresiones? | Los ve quien tiene «Ver costos, utilidad y margen» y los cambia quien además tiene «Configurar la impresora», revisado en el servicio. «Configurar la impresora» sola sigue sirviendo para la IP, el aviso y la calibración, sin ver los costos | Costos |
| ¿Qué costos se ven? | Cada cartucho (precio y rendimiento), el papel de cada tamaño y tipo (precio del paquete y hojas, con el precio por hoja), la caja de mantenimiento (también es un precio que se captura), el margen (uno para todo, o por tramos del costo del trabajo o de cada hoja, con sus tramos), **el margen del papel** (vacío: el mismo que lo demás; se agregó con la revisión independiente, porque se usaba al calcular y no se veía), el cobro mínimo (para todo o solo lo de una cara) y el redondeo (0: al centavo). Los tramos se cambian; para no complicarlo, no se agregan ni se quitan. Lo demás se queda | Costos |
| Con Control Print, ¿se pueden cambiar aquí? | No: se ven con la hora en que se leyeron, y el servicio rechaza cambiarlos («se cambian en Control Print, en Ajustes → Costos»): cada lectura los volvería a poner | Costos |
| ¿De quién es «Terminar la instalación»? | De cada caja: lo que se probó (el ticket de prueba, el lector) y «Ya terminé» se guardan en su base local. Empieza al crear la tienda o al dar de alta la caja la primera vez, y sale en su Configuración hasta que se da por terminada ahí; en las cajas instaladas antes de esta versión (la caja 2 del piloto) y al volver a dar de alta una PC, no sale. La ve quien tiene «Configuración de la tienda» | Terminar la instalación |
| ¿Cuándo cuentan como listos los costos en la lista? | Cuando no falta ningún precio (de fábrica, el papel va en cero) o cuando vienen de Control Print y ya se leyeron | Terminar la instalación |
| eleventa no tiene grupo en la Configuración | Su renglón solo dice cómo va la lectura (y por qué no lee), sin botón; el de Control Print lleva a Impresoras e impresiones | Terminar la instalación |
| ¿Qué queda en la bitácora al crear la tienda? | Tres renglones de quien quedó como dueño: la sucursal con su ticket («Configuración de la tienda»), la primera cuenta con su usuario («Usuarios y permisos») y el alta de la caja («Dar de alta y quitar cajas»). Nunca el PIN | Tienda nueva |
| ¿Y la caja del navegador (la de desarrollo, en la PC del servicio)? | También crea la tienda en una base nueva, igual que la ventana de Windows | Tienda nueva |

Con la revisión independiente de la rama (2026-10-31), también **decidido, por revisar**:

| Pregunta | Decisión | Dónde |
|---|---|---|
| ¿Quién crea la tienda? (cambia la de arriba) | Solo una caja que nunca se ha dado de alta (sin caja ni llave en caja.json). Una que ya estaba dada de alta y encuentra a su caja principal sin tienda (`pos.db` movida o cambiada al actualizar) se detiene con «La caja principal amaneció sin tienda: su base no es la de siempre. No vendas aquí y avisa a quien instaló…» y no toca su caja.json; tampoco la crea si se vuelve a dar de alta. Para empezar de verdad de cero en esa PC, se desinstala borrando también los datos y se instala otra vez | Tienda nueva |
| ¿A dónde manda ese aviso? | A «Si la base se daña» de la guía de la tienda (el script `restaurar.ps1`), y no a «Restaurar un respaldo» de la Configuración: con la base vacía no hay usuarios, así que nadie puede entrar a restaurar desde la caja | Tienda nueva |
| Dos cajas que crean la tienda al mismo tiempo | La que llega segunda (esperando el candado de la base) recibe lo mismo que una que llega después: 409 «tienda-creada» (antes, 400 sin código). Nunca se duplica nada | Tienda nueva |
| Recién instalado, ¿y si el servicio de esta PC todavía no contesta? (cambia con la segunda revisión, abajo) | La caja lo sigue buscando hasta 90 segundos («Buscando el servicio de esta PC…», con «Dejar de esperar»). Si no contesta, la dirección ya dice «localhost» y no se manda a buscar en la red (con «La única caja» no encontraría nada): se dice que se revise el servicio «Papeleria POS». A una caja de otra PC se le prueba una vez, como antes | Alta de la caja |
| «La única caja» vista desde otra PC | Se dice en cuanto contesta `/api/estado`, antes de pedir el usuario y el PIN del dueño (que viajarían por la red para nada) | «La única caja» |
| «La única caja» con cajas en otras PC | No cambia lo que hace (siguen vendiendo; solo ya no la encuentran solas si le cambia la IP). Se dice en Acerca de y aquí que con otras cajas no se elige, y el servicio lo avisa en su registro al arrancar (una consulta: las cajas activas con PC que no es la suya) | «La única caja» |
| ¿Qué dice la bitácora de los costos de las impresiones? | Qué cambió, sin los montos («el precio del cartucho negro y lo que rinde el cartucho negro»): la lee quien tiene «Consultar la bitácora» aunque no vea los costos. Los montos de antes se quedan en el historial de los costos, que no se enseña | Costos |
| ¿Cuándo se guarda lo que se escribe en los costos? (cambia con la segunda revisión, abajo) | Por renglón: un cartucho (precio y rendimiento), un papel (paquete y hojas) o un tramo (desde y margen) se guardan juntos al salir del renglón, con Enter o tras 2 segundos sin teclear en él, aunque el cursor siga en el renglón. Así no se cobra nada con un renglón a medias, y cada vez que se guarda queda un renglón en el historial y uno en la bitácora. Lo que no sirve se queda escrito, con el porqué, para corregirlo | Costos |
| Con el teclado, en «Tienda nueva» | Enter pasa al campo que sigue (en «Tu nombre», al usuario, sin avisar todavía del PIN) y, en el último, al paso que sigue; Esc regresa al paso de antes, como «Volver» (en el primero no hace nada); si los dos PIN no coinciden, el cursor va al primero. Después de probar la dirección sola, el cursor va a lo que toca: el usuario, «Volver a probar», «Otra dirección» o la dirección | Tienda nueva |
| El cuadro del lector en «Terminar la instalación» | Toma el cursor cuando lo que sigue es el lector: ya salió el ticket de prueba (o no hay impresora) y no ha leído nada. Los costos no cuentan para esto: se arreglan en su grupo | Terminar la instalación |
| «Imprimir uno de prueba» | Mientras va a la impresora, el botón dice «Imprimiendo…» y no manda otro (un doble clic imprimía dos) | Terminar la instalación |

Con la segunda revisión independiente (2026-10-31), también **decidido, por revisar**:

| Pregunta | Decisión | Dónde |
|---|---|---|
| ¿Cuándo es «localhost» el servicio de esta PC? (cambia «Recién instalado…» de arriba) | Solo si el servicio está instalado en esta PC: existe `C:\ProgramData\PapeleriaPos\servicio.json`, que es como el instalador distingue los papeles (sin servicio ni servicio.json, «Otra caja»). Lo ponen el instalador, `instalar-servicio.ps1` y `actualizar.ps1` (la plantilla, si no hay), así que la caja 2 del piloto cuenta como con servicio. Con él, la espera de hasta 90 segundos y «localhost», como estaba. Sin él («Otra caja» instalada sin la IP de la caja principal, que se queda en localhost: «déjala vacía y la caja la busca al abrirla»), una prueba rápida y «Buscar en la red», como antes de la espera: «En esta PC no está el servicio: busca la caja principal en la red o escribe su IP». La caja del navegador la sirve el mismo servicio: como estaba | Alta de la caja |
| ¿Cuándo se guarda un renglón de los costos? (cambia la de arriba) | Al terminar con él: al salir del renglón, con Enter en cualquiera de sus campos o al cerrar la Configuración. Ya no tras 2 segundos sin teclear: con el cursor en el segundo número (mientras se busca en la caja del cartucho o en la envoltura del papel), se guardaba a medias y se cobraba con eso, y luego otra vez. Antes de cambiar cómo se calcula el margen o a qué se cobra el mínimo se guardan los renglones; si alguno no se pudo, no se cambia hasta corregirlo | Costos |
| Lo escrito en un tramo del margen | Es de ese tramo, por su «desde» como está guardado, no de su lugar en la tabla: al guardar, los tramos se reordenan por su «desde», y lo que esperaba en otro renglón ya no cae en el tramo que quedó en ese lugar. Si otra caja cambió ese tramo mientras tanto, se dice y no se guarda | Costos |
| Un renglón de los costos que no se pudo guardar | Se queda escrito, marcado en rojo, con su porqué (debajo de su tabla, o en su ajuste) hasta que se corrige o se cierra la ventana; cada renglón tiene el suyo, y guardar otro no se lo quita (antes compartían uno, y el número que no servía se quedaba sin decir nada). Al cerrar, se intenta otra vez y, si no se puede, lo dice la venta | Costos |
| Una caja de otra PC, ya dada de alta, con su caja principal sin tienda | Desde ahí no se sabe si la caja principal se instaló otra vez a propósito (con «Borrar también los datos») o si perdió su base, así que se dicen las dos cosas: «La caja principal no tiene tienda. Si se instaló otra vez a propósito, termina primero su instalación y después da de alta esta caja otra vez. Si no, su base no es la de siempre: no vendas aquí y avisa a quien instaló…», con el mismo «Si la base se daña» de la guía. En la PC del servicio se queda el de antes («amaneció sin tienda») | Tienda nueva |

### 2026-11-03: el módulo de impresión (reemplazar a Control Print y varias impresoras)

El dueño lanzó el trabajo del módulo de impresión (2026-11-03, «Lánzalo ya»): el camino para que el módulo reemplace a Control Print
en la caja principal, empezando por sus tres impresoras ([impresión](impresion.md#reemplazar-a-control-print-en-la-caja-principal)).
Lo que se decidió para seguir es **decidido, por revisar** (2026-11-03); lo que es del dueño está en [sus
decisiones](impresion.md#decisiones-para-el-dueño-control-print):

| Pregunta | Decisión | Dónde |
|---|---|---|
| ¿En qué orden se reemplaza a Control Print? | Los [hitos](impresion.md#los-hitos-en-orden): primero varias impresoras y la L5590 revisada en la tienda; luego los datos de Control Print, que ordenan lo demás; Cotizar antes que lo diario que falta en F2; el ensayo en la caja principal, con el visto bueno del dueño, casi al final; quitar Control Print, al final | Impresión |
| Las tres impresoras de inyección (cambia la del 2026-10-17, que las dejaba para la entrega 4) | Van en esta vuelta: el dueño lanzó hoy el trabajo del módulo con ellas | Impresión |
| ¿Un ensayo con Control Print y el POS vigilando la misma cola? (corregida con la revisión de #155, 2026-11-08) | No: cada uno quita de la cola lo que ya midió y el otro lo perdería. **Una cola aparte con el mismo driver no basta:** Control Print vigila todas las colas con el driver de la WF-6590, menos las que empiezan con «ControlPrint Lab» (`PrinterDiscovery`), y borra lo que mide. El ensayo en la caja principal va en una cola nueva llamada «ControlPrint Lab POS», de la misma impresora, con hojas de prueba | Impresión |
| ¿Los costos van por impresora o por modelo? (cambió el 2026-11-08 con la decisión 2 del dueño: una impresora con sus propios consumibles puede tener sus propios márgenes; ver abajo) | Lo comercial (márgenes, tramos, mínimo, redondeo y papel) es de la sucursal, uno para todas; la tinta, la caja de mantenimiento, la luz y la depreciación son del modelo (las dos WF-6590 usan los cartuchos de la sucursal; la L5590, sus botellas); la calibración es de cada impresora (la 1 la sigue guardando en los costos de la sucursal, como la de Control Print en la caja 2) | [Varias impresoras](impresion.md#varias-impresoras) |
| ¿Una WF-6590 nueva usa la calibración de la 1? | Sí, mientras no se le aplique la suya: el mismo modelo con los mismos cartuchos | Varias impresoras |
| ¿Cómo dice una PC qué impresora es cada cola? | Con el número de la impresora en `caja.json` (`ColasImpresion`); `ColaImpresion` sola es la 1. No por la IP del puerto (con el puerto EpsonNet Print no siempre está) ni por el nombre de la cola (se repite entre PC). Un número que no existe se anota en la primera, con una nota y un aviso (una vez por caja y número) | Varias impresoras |
| ¿Con qué empieza la L5590? | Sus botellas T544 con lo que rinden según la ficha de Epson (4,300 la negra y 7,300 las de color), sin precios, sin caja de mantenimiento (como dicen el encargo y Control Print; la ficha lista una que se cambia, la C12C934461, y se revisa en la tienda: si la tiene, desde la revisión de #155 se le pone en sus costos de la Configuración, con su precio y las caras que dura), 12 W y sin depreciación (no se sabe su precio de compra). **Corrección del 2026-12-09:** el dueño vio que sí tiene caja de mantenimiento, la C9344 (la C12C934461 de la ficha); su modelo ya dice que la tiene y sigue empezando sin su precio ni lo que dura, que se escriben en sus costos ([impresion.md](impresion.md#varias-impresoras)) | Varias impresoras |
| ¿Qué cobra la L5590 mientras no tenga los precios de sus botellas? | Como una WF-6590 (con los cartuchos y la calibración de la sucursal), hasta que estén todos: con la tinta en cero se cobraría gratis. Y no se calibra hasta tenerlos: lo medido sería contra otra tinta | Varias impresoras |
| ¿Cómo se llama la impresora que ya había? | «WF-6590», la número 1; se le cambia el nombre en la Configuración | Migración |
| ¿Se borran las impresoras? | No: se dan de baja, su historia se queda y su número no se vuelve a usar; la última activa no se da de baja | Configuración |
| ¿F2 dice siempre de qué impresora salió? (corregida con la revisión de #155, 2026-11-08) | Solo si la sucursal tiene más de una **activa**; con una sola se ve como antes, aunque haya otra de baja (antes contaba también las de baja). Las tarjetas de Control Print dicen su cola solo si lo que se ve viene de más de una | F2 |
| ¿Dos impresoras activas con la misma IP? | No: se rechaza al guardar y dice de cuál es. El mismo contador contaría dos veces y las hojas se verificarían contra la que no es. Una dada de baja no estorba, y darla de alta otra vez con su IP ocupada tampoco se deja | Configuración |
| ¿Y si en su IP contesta otra impresora (el módem le cambió la dirección)? (corregida con la revisión de #155, 2026-11-08: el aviso solo no bastaba) | Esa lectura no se guarda y el lote que se verificaba se deja sin verificar: su contador es de otra impresora y cerraba el lote de esta, inventando hojas faltantes (un trabajo completo quedaba con costo en cero). Hasta corregir la IP, nada de esa dirección se guarda (tampoco una lectura sin serie). Con Telegram en pausa, lo dice en rojo el bloque de esa impresora en la Configuración, con las dos series; el aviso sale igual, una vez por serie. No se cambia nada solo. Si se cambió la impresora por otra, se da de baja y se agrega la nueva (su contador y su calibración son de la nueva). Por eso en la tienda se anota si cada IP es fija | Avisos, Configuración |
| ¿Qué colas cuentan como medidas en un trámite? | Todas las que vigila el agente de esa caja, y se ofrecen primero, en su orden (`ColaImpresion` antes): sus copias de más salen en F2. Decir «cóbralas a mano» en una de ellas haría que se cobraran dos veces | Trámites |
| Una tienda instalada desde cero (sin impresoras) | La Configuración enseña el campo de la IP de siempre y, al escribirlo, da de alta la 1 (una WF-6590); mirarla no da de alta nada. Si lo primero es «Agregar una impresora», esa es la 1, sea la que sea | Configuración |
| ¿Qué lleva el informe de los datos de Control Print? | Números por mes, PC y cola, y quién puso otro precio; sin documentos, notas ni nombres de clientes. Una parte que no se pueda leer lo dice y las demás siguen | [Analizarlos](impresion.md#analizarlos) |
| Lo que encontró la revisión independiente de #155 (2026-11-08) | **Decidido, por revisar:** lo que llega de la cola de una impresora dada de baja se anota en la primera, con su nota (como prometía la Configuración) y el aviso de un número que no se usa; una impresora apagada no atrasa a las demás (cada una se lee por su cuenta); una recopilación de Control Print sin terminar (o sin las cotizaciones) dice «no se sabe» en lo que no trae, y si quedó su `-journal`, que se vuelva a correr; dar de baja la primera avisa que la siguiente pasa a ser la primera; con dos o más impresoras, un índice corto arriba de «Impresoras e impresiones»; el error de una impresora que no contesta, en español y diciendo qué revisar (lo técnico, al registro), y lo que sí contestó por SNMP se guarda aunque su página tarde | Impresión, Configuración |
| F2 con el teclado (auditoría del 2026-11-04 y revisión de #155) | **Decidido, por revisar:** al abrir, el cursor en la tarjeta más nueva; ↑ ↓ pasan, Espacio elige y Enter agrega lo elegido (sin nada elegido, la que tiene el cursor). Un escaneo con el cursor en una tarjeta entra al ticket, como con el cursor en el cuadro. F2 sin nada elegido sigue sin dejarse con otra tecla (se termina con Enter o Esc), y F2 otra vez no agrega el lote más nuevo: los dos, en las recomendaciones | F2, `caja.js` (`data-tarjeta`) |
| ¿Un lote de F2 puede juntar dos PC o dos impresoras? (auditoría y revisión de #155) | **Decidido, por revisar:** no. Lo de la caja principal y lo de la caja 2 a la misma hora son de dos clientes, y «Elegir 2» cobraba lo del otro; lo de dos impresoras se recoge en dos lugares. Cambia lo de Control Print, que solo mira los 2 minutos | F2 (`LotesDeImpresiones`) |
| F2 en la caja 2 (auditoría del 2026-11-04) | **Decidido, por revisar:** la lista trae hasta las 200 impresiones más nuevas por cobrar, sin miniaturas (cada una se pide al mostrarse, como las de Control Print), y si hay más lo dice; una que terminó con error lo dice con su nota aunque no se lea el contador, y la que no se midió dice «Precio estimado»; su resumen dice B/N por la tinta, no por el driver. Si Control Print no contesta, «Agregar al ticket» deja las suyas que ya estaban en el ticket, con lo último que se leyó | F2 |
| Con Control Print en la caja 2: la calibración y el contador (auditoría del 2026-11-04) | **Decidido, por revisar:** la calibración de la 1 no se aplica en el POS (sus costos vienen de Control Print: no llegaba a lo impreso y se perdía sola); se aplica allá, como los costos. Las que calibran en lo suyo (otra WF-6590, la L5590) sí. El contador de hoy ya no da «Sin registrar» en las que comparte con la caja principal: lo de allá lo registra Control Print | Configuración, API |
| ¿Cuánto se ve «Cobradas dos veces»? (auditoría del 2026-11-04) | **Decidido, por revisar:** un mes (lo que se sigue revisando), no los 2 días de la cola: con Telegram en pausa, el chip y F2 son el único aviso. Que se quede hasta «Entendido» o hasta devolver la venta pide un campo nuevo: en las recomendaciones | Control Print en el servicio |
| Cotizar un PDF grande o dañado (auditoría del 2026-11-04) | **Decidido, por revisar:** cada página se dibuja a lo más como una carta a 300 dpi (un plano se mide a menos dpi: la tinta que se mide es una fracción y no cambia); una página que Windows no puede dibujar dice cuál; un PDF con permisos que abre sin clave se mide. Falta probarlo en Windows | Cotizar (`MedidorPdfWindows`) |
| Las tarjetas «Copias o celular» (el dueño aprobó la recomendación de la investigación, 2026-11-08) | **Decidido, por revisar:** lo que una impresora contó desde el inicio del día (o desde que se pusieron, cambió su IP o se dio de alta otra vez), menos lo registrado en ella (lo que salió de las PC y las copias del panel) y lo que ya está en tarjetas, sale como una tarjeta por cobrar en F2. Cada tarjeta es una impresión más (tipo `Contador`): se cobra, se marca no vendida y se devuelve igual | [Celular y copias sin registrar](impresion.md#celular-y-copias-sin-registrar-las-tarjetas-copias-o-celular), `ConciliacionDelContador`, `TarjetasDelContador` |
| ¿Cuándo se cierra una tarjeta? | **Decidido, por revisar:** con 60 s sin caras nuevas (se cambia por impresora, de 20 a 600) y medio minuto más para lo que llega de una PC (90 s en total, lo mismo que la vigilancia espera tras una impresión). Mientras se mueve, se lee cada 10 s solo el contador (SNMP y el ST2, sin la página web); si no, a su paso de siempre. Lo que llega más tarde encoge la tarjeta si sigue por cobrar; si ya se cobró, la impresión de la PC lo dice en su nota (no se cambia nada solo) | `AjustesDelContador`, `VigilanciaImpresora` |
| ¿Con qué precio sale? | **Decidido, por revisar:** estimado, como unas copias del panel: Carta, papel normal, 5 % de tinta por cara (la negra en B/N, cada tinta a color), con los costos de esa impresora y el mismo cálculo (margen, mínimo, redondeo). Sin el ST2 no se sabe el color: se cobra en B/N y el cajero lo corrige. La tinta por cara se cambia por impresora | Configuración, F2 |
| ¿En qué línea del ticket va? | **Decidido, por revisar:** en «Impresiones» (en el piloto, IMP). Lo que el cajero dice que fueron copias, al partirla, sale como «Copias del panel» y va en su línea (COP) | Venta |
| ¿Qué puede hacer el cajero con ella? | **Decidido, por revisar:** cobrarla; partirla (copias del panel y celular, en B/N y a color; lo que sobre no se cobra); «Ya se cobró como copias» (se junta con unas copias de hoy: si se anotaron en otra impresora se pasan a esta, y lo que quede se suma a esas copias sin cambiar su precio); o «No vendida» con su motivo. Las copias que se anotan después se toman primero de la tarjeta por cobrar más nueva de esa impresora (si se anotan antes de sacarlas, puede encogerse otra: el total de caras cobradas es el mismo) | F2 (`TarjetaDelContador.razor`) |
| ¿Puestas o quitadas al instalar? | **Decidido, por revisar:** puestas en la WF-6590 (su contador y su color/B/N se vieron con Control Print); quitadas en la L5590 hasta confirmar su contador en la tienda. Se escriben solas con la primera lectura, y desde ahí cuentan (lo de antes no es tarjeta) | Configuración |
| ¿Con Control Print en la caja principal? | **Decidido, por revisar:** no en las impresoras que comparte con él (las que usan los cartuchos de la sucursal: las WF-6590), aunque estén puestas: lo que imprime la caja principal saldría como «sin registrar». La L5590 solo si todas las PC que imprimen en ella tienen el agente del POS. Hoy, en el piloto, ninguna | [Cuáles las tienen](impresion.md#celular-y-copias-sin-registrar-las-tarjetas-copias-o-celular) |
| ¿Cuándo no se inventan caras? | **Decidido, por revisar:** si contesta otra serie, si el contador baja o si salta más de 120 caras por minuto (más 30), se cuenta desde esa lectura, sin tarjeta. Es la regla de #155 (otra serie: su contador no se usa) | `ConciliacionDelContador` |

### 2026-11-08: las curvas del margen de las impresiones y lo que el dueño decidió de Control Print

El dueño (2026-11-08) decidió las dos primeras [decisiones de Control Print](impresion.md#decisiones-para-el-dueño-control-print):
**Control Print se desinstala por completo en la segunda fase del piloto**, cuando el POS se instale en la caja principal (que sigue
mandando a eleventa), y desde ahí las impresiones se cobran en el ticket del POS («Cobrada en eleventa» ya no hace falta); y **el mismo
documento se vende al precio que calcula cada impresora con sus costos y su configuración de márgenes**. Pidió además poner el precio
con [curvas del margen](impresion.md#las-curvas-del-margen), por la tinta de cada hoja y por las caras del trabajo, con los puntos
escritos a mano. Lo que se decidió para hacerlo es **decidido, por revisar** (2026-11-08):

| Pregunta | Decisión | Dónde |
|---|---|---|
| ¿Las curvas reemplazan a los tramos? | No: son un modo más («Por curvas»); los tramos y el margen para todo se quedan para comparar. Al actualizar el modo no cambia: ningún precio se mueve hasta que el dueño elija «Por curvas» | Costos |
| ¿Qué es «la tinta de una cara»? | La suma de sus colores sobre la hoja (C + M + Y + K, cada uno como la fracción de la página que cubriría al 100 %), como la mide el módulo; en B/N, el gris. Con varias páginas por hoja, cada una reducida 1/N. Sin los factores de calidad, papel ni limpiezas (ya suben el costo). A color llega hasta 400 %. Guía en la pantalla: texto ≈ 5 %, con fotos ≈ 40 %, toda llena ≈ 100 % o más | `CostCalculator.SideCoverage` |
| ¿Cómo va la curva entre los puntos y fuera de ellos? | Recta sobre el logaritmo de x; antes del primero y después del último, el valor del extremo. Los puntos van de más de 0 (en el logaritmo no cabe el 0); una cara en blanco (0 %) lleva el margen del primero | `MarginCurves.Evaluate` |
| ¿Cuánto cuesta cada cara? | Su tinta (la de sus páginas, repartida por canal según su cobertura, como el costo por página de Cotizar) más su parte pareja de lo demás por cara: el papel (una hoja a doble cara, entre sus dos caras), la caja, la luz, la depreciación y los extras por página o por hoja | `CostCalculator` |
| ¿Qué margen llevan los extras por trabajo? | El promedio de las caras: el que, con la regla de siempre, da el mismo precio. Es también el margen que se guarda con el trabajo (con él se cobra «solo lo que salió») | `CostCalculator` |
| El papel con margen propio, el redondeo, el mínimo y el precio especial | Siguen igual encima: la parte del papel de cada cara lleva su margen propio; luego el redondeo hacia arriba y el mínimo. El precio especial es su margen sobre el costo, nunca más alto que el calculado | `CostCalculator` |
| ¿Hasta cuánto el factor por caras? | De 0 a 200 %: más de 100 % deja subirle a lo muy pequeño, si se quiere (el mínimo ya lo cubre casi siempre). Los márgenes, de 0 a 1,000 % (el tope de siempre); cada curva de 2 a 12 puntos, sin dos en la misma x; la tinta de más de 0 a 400 %; las caras, enteras de 1 a 1,000,000 | `CostosEnLaConfiguracion.Curvas` |
| ¿Con qué puntos empiezan? | Por tinta 5 → 100, 25 → 100, 60 → 90, 120 → 80, 250 → 70 %; por caras 1 → 100, 100 → 100, 250 → 85, 1,000 → 65, 2,500 → 55 %. Así el texto de 1 a 100 caras sale como hoy (los tramos de fábrica) y lo muy cargado baja entre 10 y 15 %. Las cuentas, en [las curvas del margen](impresion.md#las-curvas-del-margen) | `MarginCurves` |
| ¿Cómo se guardan? | En los costos (`CostSettings.Curves`), en el mismo JSON: los de antes y los importados de Control Print, sin ellas, toman las sugeridas. Cada impresora con sus propios consumibles puede tener sus márgenes completos (modo, margen, tramos, papel y curvas), que valen junto con sus consumibles; las WF-6590 usan los de la tienda; el cobro mínimo y el redondeo son de la tienda | `CostosDeImpresora.Margenes` |
| ¿Se pueden probar antes de elegirlas? | Sí: el probador (una tinta y unas caras) y «Comparar con los últimos 30 días» (lo impreso de verdad, sin las no vendidas ni las de un trámite, con los costos de hoy: lo cobrado, el margen de hoy y las curvas, con las 10 diferencias más grandes), con las curvas como se están escribiendo, sin guardarlas. Solo para quien ve los costos, revisado en el servicio | Configuración, API |
| ¿Dónde se ve de dónde salió el margen? | Con el costo, para quien lo ve: al cotizar y en «Impresiones del día» («curva: 12 % de tinta → 210 % × 85 % (40 caras)»; con los tramos, «mayoreo: …»). Se guarda con el detalle del trabajo; los de antes no lo tienen | Cotizar, Configuración |
| Con Control Print en la caja 2 | Los costos y el margen de la tienda vienen de allá: las curvas se ven y se prueban, pero «Por curvas» se elige cuando Control Print se quite. Los márgenes de la L5590 sí se cambian aquí | Costos |
| El mosaico (una hoja en 4 hojas) | No se detecta todavía: el spool trae una página lógica. Queda en [lo que falta](impresion.md#lo-que-falta-o-no-funciona) con sus pistas (el contador de la impresora y el DEVMODE del driver) | Impresión |

### 2026-11-08: Cotizar (hito 3 del módulo de impresión)

El dueño (2026-11-08): «el cotizar que tenía Control Print no era preciso: […] cotizar daba un precio inferior al calculado en la
impresión». Las causas y lo que se corrigió, en [impresión](impresion.md#cotizar-por-qué-daba-menos-que-imprimir); lo que se mide en la
tienda, en [la guía](pruebas-en-tienda.md#cotizar-contra-imprimir). Con el dueño fuera, todo es **decidido, por revisar** (2026-11-08):

| Pregunta | Decisión | Dónde |
|---|---|---|
| ¿Con qué ajustes se cotiza? | Con lo que de verdad se imprime: la impresora donde imprime la caja (la de su último trabajo) y lo más usado en ella en sus últimos 100 trabajos de 60 días (calidad, papel, tamaño, color, doble cara, páginas por hoja); sin trabajos, lo de siempre. Las copias y el rango, no (son de cada cliente). El cajero lo cambia si se va a imprimir distinto | Cotizar, `RegistroCotizaciones.HabitualesAsync` |
| ¿Cómo se ajusta la página a la hoja? | Como «Ajustar» de Acrobat, Edge y Chrome: al área imprimible, girada si va acostada, con el tamaño de cada página que manda la caja. Sin su tamaño (una caja de antes), como antes | `QuoteCalculator.PrintedArea` |
| ¿Qué corrige lo que solo se mide en la tienda? | Una corrección de la tinta por impresora (`FactorCotizacion`): empieza en 1, de 0.5 a 2, solo la tinta. La Configuración sugiere una con 5 o más cotizaciones que se imprimieron igual en esa impresora (últimos 90 días: la tinta impresa entre la cotizada); **no se aplica sola**, la pone quien configura la impresora (queda en la bitácora) | Configuración, `LoCotizado.Precision` |
| ¿Cuándo se guarda una cotización? | Sola, al terminar de medir, y otra vez con cada cambio de opciones (la misma: vale lo último que se vio). Control Print pedía «Guardar» y casi no se usaba; sin guardarla no hay «Cobrar lo cotizado» ni cómo medir la precisión | Cotizar |
| ¿Cuánto vale y qué se guarda? | 15 días, como Control Print. El nombre del archivo (para reconocerlo), sus páginas, los ajustes, la impresora, el precio, el costo y la tinta. **Ni el PDF, ni su miniatura, ni su texto.** Se quedan en la base, como los trabajos (con su nombre), para medir la precisión | `CotizacionesImpresion` |
| ¿Cómo se reconoce lo cotizado al imprimirlo? | El mismo documento (el nombre del trabajo contiene el del archivo), una página de más o de menos (o el 10 % en uno largo), impreso desde 5 minutos antes de cotizar hasta que vence. Una cotización se usa una vez; con varias, la que salió igual y la más nueva. Control Print pedía las mismas caras exactas | `LoCotizado` |
| ¿Qué se cobra si lo impreso no da lo cotizado? | Si salió igual (páginas, copias, doble cara, páginas por hoja, tamaño, papel, calidad y color) y lo impreso está a ±20 % (o ±$2), **lo cotizado**, sin preguntar: es lo que se le dijo al cliente. Si no, lo impreso, y F2 enseña los dos con «Cobrar lo cotizado». El cajero cambia en los dos sentidos, sin permiso (como «cobrar lo que salió»); queda en la impresión qué se cobró | F2 |
| ¿Precio mientras mide? | El de lo medido, sin el rango, como mucho cada 0.7 s, y no se guarda; el final al terminar | Cotizar |
| ¿Con qué costos se cotiza en la caja 2? | Los mismos que la impresión: los que se leen de Control Print (antes, los guardados) | API |
| ¿Qué dice `analizar-control-print` de cotizar? | Cada cotización con su impresión (la que ligó Control Print o por el nombre y las páginas), el precio de una y otra, la corrección inicial con la tinta de las que salieron igual, y con qué calidad y papel se imprime en cada cola. Sin nombres de documentos | [Analizarlos](impresion.md#analizarlos) |

### 2026-11-04: la auditoría antes de cerrar el piloto

El dueño (2026-11-03): «lanza una investigación del estado actual, busca fugas de memoria, bugs y problemas, además de mejoras en la
interfaz y experiencia UX/UI; cuando termines corrígelas y lista para revisión lo que hiciste». Mientras no esté, sigue en pie su
«si hay que tomar decisiones las tomas». Todas son **decidido, por revisar** (2026-11-04):

| Pregunta | Decisión | Dónde |
|---|---|---|
| ¿Qué modo de memoria usa el servicio? | El de estación, en todas las PC. Medido en 2 núcleos, 12 lecturas de eleventa, servidor contra estación: memoria al final 588 contra 403 MB; pico 651 contra 453 MB; 99 % del cobro sin lectura 32 contra 22 ms, y durante la lectura 62 contra 40 ms. Falta confirmarlo en la caja 2, con su registro de tiempos | `PapeleriaPos.Servicio.csproj` |
| ¿El primer cobro del día puede tardar? | No: al arrancar, el servicio da una vuelta al camino del cobro en una transacción que siempre se deshace (no queda venta, folio, turno ni movimiento, y a eleventa no se le manda nada). Medido, primer cobro: 900–1,200 ms sin nada, 33 ms con la vuelta y el servicio ya compilado. La vuelta tarda 1.3 s (hasta 5.4 s a media CPU) y aparta la base solo en su parte final; se apaga con `Cobro:Calentar`. La primera escritura a Firebird sigue sin calentar | `ApiCaja.cs` |
| ¿El servicio se publica ya compilado? | Sí (ReadyToRun, como la caja): 47 MB más en el instalador, a cambio del primer cobro de arriba | `PapeleriaPos.Servicio.csproj` |
| ¿Cuánto se guardan las miniaturas de las impresiones en la base? | 7 días desde que se cobró o no se vendió: es la primera página de lo que imprimió un cliente, unos 55 KB cada una, y se quedaba para siempre en la base y en cada respaldo. Solo las lee F2. Una venta cancelada después de esos 7 días regresa a F2 sin miniatura (el trabajo se ofrece igual). Los 7 días son criterio, no medición | `Respaldos`, `ImpresionesDelPos` |
| ¿Cuánto se guarda en la caja lo que ya subió? | Sin su cuerpo desde que sube, y el renglón se borra a los 30 días. Lo marcado como «Ya lo anoté en eleventa» conserva su cuerpo hasta esa limpieza, por si se marcó el renglón equivocado. No se hace VACUUM | `AlmacenLocal.cs` |
| ¿Cuándo avisa que queda poco disco? | Con menos de 2 GB libres, en la franja de la caja, y no bloquea nada. Va en su propio campo de `/api/estado` (`AvisoRespaldos`): `actualizar.ps1` y `restaurar.ps1` leen `AvisoBase` como base dañada. La guía pasó de pedir 1 GB libre a pedir 10 GB: el POS llega a ocupar unos 4 GB. Los 2 GB son criterio; cuánto tiene libre la caja 2 solo se ve en la tienda | `BaseContraApagones.cs` |
| ¿Qué respaldos se quedan al limpiar? | La limpieza corre también cuando la copia falla. De la base siempre se quedan las 5 más recientes, sean de cuando sean (con la fecha de la PC adelantada se iban todas). De eleventa, antes de correr gbak solo se protegen las 2 fechas más recientes, para que un disco lleno se libere; después de un respaldo bueno, tantas fechas como días se guardan | `Respaldos.cs`, `RespaldoDeEleventa.cs` |
| ¿Cuándo se detiene el puente porque cambió la base de eleventa? | Solo si cambia la ruta del archivo, como en el ensayo; si cambia la IP de la caja principal, lo pendiente se manda. Reanudar a mano significa «sí van a esta base». La ruta va en una tabla nueva de un renglón (`BaseDeLaBandeja`), así que al restaurar un respaldo regresa con su bandeja | `EnvioVentasEleventa.cs` |
| ¿Cuándo se ofrece «Dejarla por revisar» de lo que eleventa rechaza? | A los 3 intentos rechazados seguidos, unos 90 s. No por la red, un choque de candados, falta de turno en eleventa, una clave mala o una ruta que no existe. La cuenta va en memoria: tras reiniciar el servicio tarda otros 3 intentos | `EnvioVentasEleventa.cs` |
| Si la lectura de eleventa falla, ¿cuándo se dice? | En el chip, a las 3 vueltas seguidas (unos 15 minutos). La hora de la última lectura buena va en memoria, sin migración | `LecturaEleventa.cs` |
| Con `Escribir` prendido y sin clave o cajero, ¿qué pasa con lo vendido? | Entra a la bandeja y espera a que se corrija, y el chip lo dice | `EnvioVentasEleventa.cs` |
| Una devolución de eleventa que el kardex no admite | Con costo de línea negativo entra a costo cero. Una fracción de un producto por pieza queda por revisar. Ya no detienen la lectura | `DevolucionesConEleventa.cs` |
| ¿Qué dice el panel de eleventa? | Texto para quien atiende. El detalle de gbak solo lo ve quien tiene «Configuración de la tienda»; el error de Firebird va al registro y a las herramientas de consola | `PuenteEleventa.razor` |
| ¿Cuánto dura el aviso de folio repetido? | 7 días, lo que dura poder devolver el ticket | `EnvioVentasEleventa.cs` |
| Una devolución que se manda otra vez | Un solo Id por ticket abierto en la ventana, que se conserva aunque cambien las cantidades. Si es lo mismo (líneas, cantidades, «dañado» y si es cancelación o devolución; el motivo no cuenta), regresa el comprobante de la que ya quedó. Si es otra cosa, contesta el error de Id repetido, sin comprobante ni cajón, y dice cuánto entregar | `RegistroDevoluciones.cs` |
| ¿«Cancelar todo el ticket» sigue con Tab? | Sí, un Tab después de «Devolver», y no se desactiva con una cantidad escrita: quitarlo dejaría sin forma de cancelar a quien usa teclado, y con el nuevo orden y Enter ya no se cae en él por accidente | `DevolverCancelar.razor` |
| ¿Qué monto dice el botón «Devolver»? | El exacto. Desde el 2026-12-05 el reembolso también es exacto; solo de una venta cobrada al peso antes, el servicio deja que la última devolución lleve el redondeo que entró | `DevolverCancelar.razor` |
| ¿Cómo se corrige el valor del inventario al vender sin existencia? | Con un renglón «Ajuste» de cantidad cero del mismo documento, sin tipo nuevo: se ve en el kardex y en Movimientos, y el valor sigue siendo la suma del kardex. Aplica a toda entrada con la existencia en cero o negativa, o con valor negativo. Sin migración: lo ya dañado se arregla con la siguiente entrada de ese producto | `Kardex.cs` |
| Una existencia positiva con valor cero | Sale al último costo, como ajustes, conteos y promociones, y el valor se corrige a cero con el mismo renglón: mientras siga así, cada venta suma un renglón en Movimientos. Cancelar una de esas ventas regresa el costo del ticket: 9 piezas a $0 pasan a 10 con $5 de valor, y se quedó así porque esa existencia no tenía un valor conocido | `Kardex.cs` |
| ¿Cuántos PIN malos se aceptan por aparato de la red? | 3, antes de que la cuenta se bloquee con 5, para que un solo celular no la bloquee. La espera empieza en 5 minutos y se duplica en cada tope seguido, hasta 240; vuelve a cero con un PIN bueno o tras 1 día sin intentos. Desde la misma PC no cuenta. Va en memoria: al reiniciar el servicio vuelve a cero. No se puso un `RateLimiter` general. Sigue sin avisar a nadie | `IntentosPorAparato.cs` |
| ¿Un PIN se revisa de uno en uno? | Sí, con un candado por base, que en la tienda es todo el servicio, para que el cálculo ocupe un solo procesador. Si alguien manda muchos a la vez, una entrada legítima puede esperar su turno | `ServicioControl.cs` |
| ¿Qué pasa sin llave desde la misma PC? | Solo lo que usan los scripts y las guías en Edge: `POST /api/sesion`, respaldos (leerlos y «Respaldar ahora») y `GET` de `/api/cajas`, `/api/eleventa`, `/api/eleventa/envios` y `/api/controlprint`, siempre con Host local. La lista y restaurar respaldos piden llave. Así ningún script cambia, y no se pueden probar aquí. La caja de la prueba con una persona sigue sin alta | `SeguridadCajas.cs` |
| Una caja en la misma PC con una llave que el servicio no reconoce (tras restaurar una base de antes de su alta) | Pide el alta otra vez, como las de otra PC. Antes seguía trabajando sin que nadie lo notara | `SeguridadCajas.cs` |
| ¿Quién lee `C:\ProgramData\PapeleriaPos`? | Solo los administradores y el servicio: la cuenta de todos los días leía la base y los respaldos, y podía dejar un pedido de restaurar. Por eso `juntar-datos-piloto.ps1` y los bloques de la guía sobre esa carpeta ahora piden administrador. Falta verlo correr en Windows | `instalar-servicio.ps1`, `actualizar.ps1` |
| ¿Qué anota la bitácora de los intentos de PIN? | Ya no anota usuarios que no existen ni cuentas ya bloqueadas: cualquiera en la red los podía repetir sin llave. El bloqueo va como `EditarReglas` y el tope por aparato como `AdministrarCajas`, sin acciones nuevas. La pantalla avisa cuando la consulta llega al tope de 2,000 renglones | `ServicioControl.cs`, `ConsultaBitacora.razor` |
| ¿Qué lleva la copia del piloto en el .zip? | Sin nombres ni miniaturas de documentos, y «(quitado)» en el texto de los mensajes de Telegram, porque varios nombran documentos. Los registros del servicio aún pueden nombrar un documento en la línea de un cobro doble o de un lote sin verificar: son de `src/Impresiones` y se arreglan en el PR #155 | `JuntarDatosDelPiloto.cs` |
| Una venta sin conexión de un producto que se dio de baja mientras tanto | Conserva el producto y descuenta su inventario. Si ya no se puede armar con él, entra como artículo común (IVA 16 %, sin inventario, y queda en la bitácora), su promoción va como rebaja en monto y su porcentaje sobre lo que dejó la promoción, para que el total siga siendo lo cobrado. Una variante juntada en la depuración se queda en la de origen | `ApiCaja.cs` |
| El servicio contesta 5xx | En cualquier operación con copia (no solo el cobro) cae a la copia con el mismo Id y deja la red como lenta | `ClienteCaja.cs` |
| Un ticket con impresiones con la red lenta | Se intenta en línea con el tope de 15 s, así que F12 puede tardar hasta eso; los cobros «sin confirmar» siguen sin intentarse en lenta. Con el servicio en la misma PC, un solo latido saca a la caja de lenta (`ReglasDeLaRed.MismaPc`) | `ClienteCaja.cs`, `CalidadDeLaRed.cs` |
| La base de la caja dañada | Se aparta como `caja-local.danada-FECHA.db` y se abre una nueva, sin preguntar. Se rescata lo que se pueda leer: hasta 1,000,000 de renglones y 20 s por tabla; la copia se vuelve a bajar. La revisión rápida solo corre si la marca `caja-local.db.en-uso` quedó de un cierre malo. El aviso se queda de una apertura a otra solo si algo no se pudo leer; lo quita «Ya lo revisé» en el chip, con «Configuración de la tienda» | `AlmacenLocal.cs` |
| ¿Se puede sacar de la bandeja lo que no sube? | Sí, con «Ya lo anoté en eleventa», en el chip y con «Configuración de la tienda»: deja de reintentarse y esa venta se queda fuera del POS, con su resumen en la bitácora. Solo en las operaciones que se anotan en eleventa; abrir un turno, la bitácora, un corte y las impresiones se ven con su motivo y siguen reintentándose | `Contingencia.cs`, `PuenteEleventa.razor` |
| Un folio repetido al subir una venta sin conexión | Toma uno 1,000 más adelante y lo dice en la nota de la venta, en lugar de quedar por revisar. Con el siguiente, las que suben después chocaban una tras otra y cada folio impreso abría la venta de otro ticket; con el salto solo cambia la que chocó, y la serie brinca una vez, sin más efecto. Quien vuelve con ese único ticket abre la venta en línea del mismo folio: se ve con sus artículos antes de devolver. Esto cambió lo que esperaba `Lo_que_sube_dos_veces_se_guarda_una` | `RegistroCaja.cs` |
| ¿Se puede abrir dos veces la caja? | No: el segundo doble clic trae al frente la que está. Si esa no responde en 20 s, pregunta si se cierra, con «No» de entrada; solo cierra cajas del mismo programa y la misma sesión de Windows, con su WebView2. Falta verlo en Windows | `App.xaml.cs`, `VentanaDeLaOtraCaja.cs` |
| ¿Qué teclas del navegador siguen vivas en la ventana? | Ninguna de las que recargan o buscan: Ctrl+R, Ctrl+F, F5 y Alt+←. Recargar queda en el botón «Volver a cargar» | `MainWindow.xaml.cs` |
| ¿Cada vuelta del aviso (SSE) va a la base? | No: las versiones de la copia se leen de una vez cada 5 s | `VersionesDeLaCopia.cs` |
| ¿Cómo se revisa cada respaldo? | Con la revisión completa de SQLite (la rápida no ve un índice que no cuadra), en segundo plano, antes de que la copia tenga su nombre. Si encuentra daño, no queda como respaldo, no se borra ninguno de los que hay, la franja dice que la base puede estar dañada y se reintenta cada hora. Se midió 3.4 s por 293 MB en disco de memoria; en la caja 2 tardará más | `Respaldos.cs` |
| ¿Cuándo se dice que no salió un respaldo? | Desde el primer fallo, en la franja de las cajas, con la fecha del último; el detalle, en Configuración › Respaldos. No a los 2 días, como proponía la auditoría: tras un fin de semana apagada daría una alarma falsa al prender. Va en memoria: al reiniciar, lo vuelve a decir el primer intento | `TareasDeFondo.cs` |
| ¿Cuánto espacio pide una copia? | Lo mismo que restaurar: su tamaño más la mitad, con 64 MB de margen como mínimo. Si no cabe, primero se borra lo vencido y, si sigue sin caber, no se empieza. Es criterio, no medición | `TareasDeFondo.cs` |
| Una copia de corte Z que falló | Se reintenta como la del día en la revisión de cada hora, y reemplaza la de hoy si ya existía | `TareasDeFondo.cs` |
| ¿Qué cuenta como base dañada al arrancar? | Solo los errores 11 y 26 de SQLite. Con otro (disco lleno, base ocupada), la franja dice «No se pudo revisar la base» y que se mire el disco, en `AvisoRespaldos` y no en `AvisoBase` (con ese, `actualizar.ps1` regresaba la actualización), sin marca de dañada y sin detener los respaldos; no se reintenta en ese arranque. Si la base ya tenía la marca, sigue marcada | `BaseDeDatos.cs` |
| ¿Cuándo corre lo pesado del arranque? | Restaurar, revisar y migrar corren en el primer trabajo de fondo: Windows ya sabe que arrancó y su plazo de 30 s no aplica, y un error es una caída con sus reintentos. El servidor web sigue arrancando al último. Si Windows lo detiene mientras prepara la base, sale con 0 y el siguiente arranque la revisa. Restaurar no se cancela a la mitad: si tarda más que el plazo de apagado, Windows lo da por detenido antes de que termine (caso raro, no probado) | `Program.cs` |
| Una caja abierta a media actualización | No se cierra a la fuerza, porque se pudo estar cobrando sin conexión: se regresa antes de cambiar nada y pide cerrarla y correr otra vez | `actualizar.ps1` |
| Un servicio detenido al correr otra vez el instalador | Lo arranca. Si está deshabilitado no lo toca: así lo deja una actualización que no pudo regresar para proteger la base, y «Cómo quedó» dice que no se venda y que se siga el instructivo | `instalar-pc.ps1` |
| Desinstalar e instalar de nuevo | Antes de arrancar, se copia la base que ya estaba a `actualizaciones\<fecha>-antes-de-instalar`, y la limpieza de siempre la borra con el tiempo. Si no se puede copiar, lo dice y sigue | `instalar-servicio.ps1` |
| El asistente con un `gbak` que no es de Firebird 2.0, o con `Escribir` prendido | Con otra versión de `gbak` pregunta antes de seguir (en modo silencioso, «No»). Con `Escribir` prendido, Servidor y Base no se pueden cambiar desde el asistente y el resumen dice que le escribe. Nada de esto prende `Escribir` ni cambia su valor | `papeleria-pos.iss` |
| ¿Cómo se evitan dos turnos abiertos en la misma caja? | Con el candado de escritura al abrir, sin índice único: una migración con índice único fallaría al arrancar el servicio si una base ya tiene dos, y no se puede cerrar uno sin su corte. Con dos ya abiertos, la caja usa el más viejo | `RegistroCaja.cs` |
| Un cobro en línea que coincide con el corte | Se rechaza con «El turno ya está cerrado», la misma regla de antes, ya con el candado; no es un alto nuevo. Lo que sube sin conexión sigue entrando, marcado fuera de corte | `RegistroCaja.cs` |
| Un abono rechazado | Deja de sumar en «Abonos» del corte del día. El corte Z ya guardado no cambia | `RegistroCorteDelDia.cs` |
| El folio escrito solo con el número | En el piloto (si hay cualquier envío a eleventa) sigue siendo el folio de eleventa, para no abrir otro ticket por error. Fuera del piloto usa la serie de la caja que pregunta | `RegistroDevoluciones.cs` |
| Topes al capturar | 9,999 en la cantidad escrita antes de un rápido, de F11 y en «cantidad*código» o «cantidad*nombre», igual que en «Varios»; un millón de pesos por renglón en Artículo común. Un código olvidado en el cuadro quedaba como billones de piezas. Rozan la regla de no poner topes, por eso van a revisión: antes «10000*código» entraba y ahora se rechaza. Son criterio, no medición. No hay tope nuevo en F12 ni en el cambio | `PantallaVenta.razor`, `ArticuloComun.razor` |
| ¿Cuánto dura una autorización de descuento o de vender debajo del costo? | 30 minutos, como la de precio cambiado (eran 2). Si vence, el ticket suelta solo esa, y el siguiente F12 vuelve a pedir la de costo; la de descuento se pide con Ctrl+D | `Bitacora.cs`, `Venta.cs` |
| La cola de tickets con una impresora por nombre de Windows | Espera 45 s como máximo por papel, y si la llamada a Windows sigue colgada y luego termina, «Reintentar» puede sacar otro papel: el aviso dice que se mire si salió. Con «trabajar sin línea», en pausa o sin línea no dice «impreso»; si Windows no deja leer el estado, se manda como siempre | `ImpresoraWindows.cs`, `ColaDeImpresion.cs` |
| Los errores internos del marco | Van al registro, y a la cajera le sale «Algo falló… quedó anotado». Se siguen contestando con 400 y no con 500, para no cambiar cuándo la caja cae a su copia | `ApiControl.cs` |
| Una devolución de un producto ya juntado | Entra al producto que quedó, también si llega de eleventa, aunque una venta sin conexión de ese producto se quede en el de origen | `RegistroInventario.cs` |
| ¿Con qué región arrancan el servicio y la caja? | Siempre es-MX, sea cual sea la de la PC o la de la cuenta del sistema: el dinero y los números salen igual en todas | `Program.cs`, `App.xaml.cs` |
| ¿Qué pasa con el ticket en curso si la caja se cierra, se recarga o se va la luz? | Regresa «en espera» al volver a entrar, sin preguntar, con el mismo Id de venta; si ya estaba cobrado, lo dice. Se guarda a lo más una vez por segundo para no detener el escaneo, así que se puede perder hasta su último segundo. Lo guardado que no se lee o no se arma se aparta en otra clave, no se borra; con el disco lleno se dice una sola vez. Falta verlo en la ventana de Windows | `PantallaVenta.razor` |
| ¿Cómo se quita un ticket entero? | «/» › «Eliminar este ticket», como el Eliminar de eleventa: con el permiso «Quitar un producto», sin tecla suelta y con un solo renglón en la bitácora. Falta compararlo con la pantalla de eleventa. Mientras no se sepa si ese ticket ya quedó cobrado no se elimina ni se quita su último renglón, y lo dice: vuelto a escanear llevaría otro Id, y se podría cobrar dos veces. Con conexión se cobra otra vez: si ya quedó, sale el mismo; si no había quedado y el cliente ya se fue, se cancela después | `PantallaVenta.razor` |
| Un escaneo con un panel abierto | Si el panel se deja, se cierra y el código entra; con F2 entra sin cerrarlo; con uno que espera su Enter no entra, el panel lo dice y se recuerda como lo que no entró | `caja.js` |
| F12 con algo escrito y sin Enter | Un código o el renglón elegido entran primero; un nombre a medias no se adivina, se recuerda y se puede cobrar. También con el cursor en otro lado, con el F12 de la barra, con Enter en «Pagó con» o con el botón de cobrar. Si el cursor ya estaba en el cobro, esa tecla no cobra un total que nadie ha visto: el panel enseña el nuevo, y la siguiente cobra, como cuando llega un escaneo. Sin nada escrito, nada cambia: no se agregó ninguna confirmación ni bloqueo al cobro | `caja.js`, `PantallaVenta.razor` |
| Lo que no entró al ticket | Se recuerda bajo el cuadro y en el cobro aunque sigan otros escaneos, sin impedir cobrar. Se quita al volver a escanearlo, darlo de alta o venderlo como artículo común | `PantallaVenta.razor` |
| El corte de eleventa con la venta abierta | La venta pregunta cada 30 s. Con el ticket vacío pasa sola al siguiente turno, sin volver a pedir el PIN; con algo en el ticket lo dice en el panel, y «Abrir el siguiente turno» lo deja en espera. No pasa sola mientras se escribe en el cuadro, ni en unos 2 minutos con el cambio del último cliente a la vista: casi siempre lo último antes del corte es una venta, y sin ese límite no pasaría nunca. En el turno de otro cajero pide la lectura al llegar, pregunta cada 20 s y sigue sola al cerrarse. Es una pregunta de fondo: no marca la red como lenta, y si la red no está buena o hay ventas por subir espera la siguiente vuelta. Falta verlo con el corte de verdad | `PantallaVenta.razor`, `TurnoDeOtro.razor`, `ClienteCaja.cs` |
| Enter en el abono con «Abona» vacío | No liquida: solo el botón «Liquidar», que deja el cursor en «Abona» para registrar con Enter o corregir escribiendo un monto. «Liquidar» se suelta al escribir, al cambiar de cliente y si el servicio no guardó el abono porque cambió el saldo; si solo se perdió la respuesta, se conserva para reintentar el mismo abono. Se ignora el Enter repetido de una tecla sostenida. No es una confirmación ni un tope | `Abonar.razor` |
| ¿Qué limpia vaciar el ticket? | El pago, la nota y las autorizaciones. El cliente se queda, porque se ve y casi siempre es para volver a escanear | `PantallaVenta.razor` |
| Un número que también es el código de un producto | Es ese producto. «Es un folio: devolver o cancelar» solo se ofrece si no existe como código | `PantallaVenta.razor` |
| Los rápidos sin conexión | No se llevaron a la copia de la caja: no salen, y Alt+1 dice por qué. Regresan solos al volver la conexión | `PantallaVenta.razor` |
| Una merma de más de lo que hay | No se rechaza, porque la existencia del sistema puede ser la equivocada: lo dice en rojo y Enter lleva al botón en lugar de registrarla | `AjustesMermas.razor` |
| El aviso de que el corte se hace en eleventa | Sigue, como pidió el dueño, pero sale en «¿Quién atiende?» y se quita al entrar; ya no hay «Entendido» ni paso aparte | `PantallaCaja.razor` |
| ¿Qué botones se ven en Productos? | Desde el 2026-11-20, la barra de Productos arriba ([propuesta y maqueta](propuestas/productos.md), aprobadas): los lugares como pestañas por qué tan seguido se usan (Productos · Cambiar precios · Tarjetas de precio con las por reimprimir · Promociones · Temporadas · Departamentos · Excel), lo de la mudanza en «De eleventa ▾» (el mayoreo y las decisiones de la limpieza) y «Nuevo producto» a la derecha con Alt+N; cada vista con «← Producto». Abajo de la lista solo cuántos hay y «Ver 50 más». «Poca existencia» pasa a «Bajos en inventario», «Con inactivos» a «Incluir los inactivos» y «Etiqueta» a «Etiqueta de código». Los permisos no cambian. Decidido, por revisar (el orden, el menú, los nombres y Alt+N); antes, «Nuevo producto» y «Productos en Excel» abajo y lo demás en «Más» | `Productos.razor`, `caja.css` |
| ¿Un producto nuevo trae departamento de entrada? | No, y guardar lo pide. Solo la ficha: el alta rápida desde la venta sigue igual | `FichaProducto.razor` |
| «Nuevo producto» (2026-11-20, el dueño: «un poco confuso») | La ficha se reacomodó como el «Nuevo producto» de eleventa ([propuesta y maqueta](propuestas/nuevo-producto.md), aprobadas): arriba el código de barras, el nombre, el departamento y la marca; luego la fila del precio: «Lo que te cuesta» → «Precio de venta» (con IVA, lo que paga el cliente; la casilla grande) → «Se vende por» → «Ganancia» %, con la ganancia en pesos escrita abajo («Ganas $16.50 por pieza (36.7 % del precio)», en rojo si se pierde). Abajo, cerradas y con lo que tienen al lado: «Inventario», «Mayoreo y cajas», «Colores, tamaños…» (las variantes, en una tabla) y «Otros datos» (IVA, «Se vende», «Es un servicio» y, al editar, la foto, los proveedores, el kardex y depurar); se abren solas si tienen algo. Enter pasa al siguiente de arriba; en el precio, a «Guardar». Los errores salen junto a su casilla y el cursor va a ella. Sin cambios en el servicio | `FichaProducto.razor`, `caja.css` |
| El precio y la ganancia en la ficha | El precio escrito se guarda tal cual, al centavo: cambiar el costo no lo mueve. Solo la ganancia % escrita pone el precio: costo ÷ (1 − %), subido a los siguientes 50 centavos (como el sugerido de compras), y lo dice («Redondeado a $45.50…»); mientras no se escriba otro precio, ese precio sigue al costo. Sin costo, la ganancia se queda escrita y espera al costo. La ganancia es la del sistema, sobre el precio. Un precio debajo del costo no se detiene: se dice en rojo. Decidido, por revisar (y ver en eleventa si su «% de ganancia» es sobre el costo) | `FichaProducto.razor` |
| La ficha: con qué abre y qué se quitó | Uno nuevo abre en el código (como eleventa); uno que ya existe, en el precio. Con una sola variante hay una sola casilla «Se vende» (la del producto y la de la variante juntas); sin la casilla «Variante», la tabla de presentaciones ni las columnas «De» y «Desde». Mayoreo y cajas en una sola sección. Un producto nuevo sin código se guarda y lo avisa. Decidido, por revisar | `FichaProducto.razor` |
| ¿Qué detiene salir de una ficha con cambios? | Otro renglón, las flechas, otra herramienta, F3, F4, las pestañas, Ctrl+U y el menú del usuario sacan «Tienes cambios sin guardar», con el cursor en «Guardar». **F1 y «Volver a la venta» no se detienen**: regresar a vender siempre es de inmediato, aunque se pierda lo escrito. La otra opción es que también salga el aviso, a costa de una tecla más antes de vender. El corte que cambia de usuario tampoco pasa por el aviso, porque lo taparía su ventana | `Administracion.razor`, `Productos.razor`, `FichaProducto.razor` |
| «Pedido sin anticipo» y «Apartar sin pagar» | Dejan de ofrecerse hasta que existan los pedidos; lo ya guardado se conserva | `Clientes.razor` |
| Enter en F9 con el campo vacío y un producto a la vista | Lo agrega al ticket, y el botón lo dice. Un escaneo normal trae su código, así que no agrega nada | `Verificador.razor` |
| Verificar transferencias | Usa la sesión de quien entró, en lugar de pedir usuario y PIN otra vez; sin permiso lo dice y queda en la bitácora | `VerificarTransferencias.razor` |
| ¿Qué dice el bloqueo por PIN malos? | El de un usuario, «espera 5 minutos, u otro usuario puede entrar», y una prueba lo compara con `TiempoDeBloqueo`. El de un aparato, «espera unos minutos», porque ese dura más cada vez y otro usuario tampoco entraría desde ahí | `FichasEntrada.cs` |
| Esc con el recuadro del chip de eleventa abierto | Solo cierra el recuadro: no vacía lo escrito en el cuadro de captura | `PantallaVenta.razor` |
| ¿Cómo se nota que una caja no le manda a eleventa? | Con el número de caja de eleventa puesto y `Escribir` apagado, la franja dice «Esta caja no le manda a eleventa: vende en eleventa», también mientras solo lee al instalar. No detiene el cobro | `LecturaEleventa.cs` |
| Un 0 en `Caja` o `Cajero` | Cuenta como que falta, también para el servicio, igual que en el asistente | `LecturaEleventa.cs` |
| ¿Cómo se sabe en el ensayo que no se escribió en la base real? | `/api/eleventa/envios` trae `enviadas`, y el 7.4 pide que dé 0 | `LecturaEleventa.cs`, `pruebas-en-tienda.md` |
| Después del ensayo, o si el puente se apaga para rato | El acceso de la caja se mueve del escritorio a `C:\ProgramData\PapeleriaPos` y regresa al empezar a escribir. «Conservar documentos impresos» se apaga, la cola se vacía y regresa su puerto anotado. La cola se sigue poniendo en el paso 11 para probarla ese día; si el ensayo es otro día, se regresa al terminar la instalación y se pone otra vez al empezar | `pruebas-en-tienda.md` |
| ¿Qué corte se hace al terminar el ensayo? | Siempre, con `Escribir` apagado y 0 en «Efectivo contado», porque el turno es de prueba y no hay dinero de verdad. Se revisa «Ventas del turno» antes de cerrarlo. «Si va para rato» y «Seguir después» no piden corte: su corte es el de eleventa. Un turno del dueño dejado abierto hace que la cajera vea «tiene abierto el turno de…» hasta que la caja tome ese corte | `pruebas-en-tienda.md` |
| ¿Con cuántos usuarios se hace el ensayo? | Con uno, el del dueño. El segundo cajero se revisa en el primer cambio de turno al escribir en la real | `pruebas-en-tienda.md` |
| Con `Escribir` prendido y la configuración a medias, ¿para qué base es lo que entra a la bandeja? | La que diga `Base`, y se anota al arrancar: si al completarla es otra, el puente se detiene igual que con la configuración completa. Si no hay `Base`, no hay qué comparar. Las revisiones de «apagado» de la guía piden también `"problema": null`, porque `"activo": false` también sale con `Escribir` prendido y algo que falta | `EnvioVentasEleventa.cs`, `pruebas-en-tienda.md` |
| ¿Cuándo prende el instalador «Conservar documentos impresos»? | Al instalar y al elegir otra cola. Con la misma de antes se queda como esté: la guía la apaga mientras la caja no se usa, y actualizar la volvía a prender sin que nadie lo notara. Si la primera vez no se pudo prender, no se reintenta: «Cómo quedó» ya dijo qué hacer | `instalar-pc.ps1` |
| Un código escaneado en «Fondo» al abrir turno | 8 cifras o más sin punto no son un fondo: se quita, lo dice y no abre el turno. La pantalla puede llegar sola con el corte de eleventa, y abría con billones. Por el puerto no llega hasta ahí | `AbrirTurno.razor` |
| Esc a medio corte en el turno de otro | No hace nada, para no tirar lo contado; «Volver» y Ctrl+U siguen ahí | `TurnoDeOtro.razor` |
| ¿Cómo se ensaya «eleventa no contesta»? | Con una regla de firewall en la caja 2, solo para el servicio y hacia el 3050, que se quita al terminar | `pruebas-en-tienda.md` |
| La prueba de restaurar el respaldo del servicio | Crea `PDVDATA-ENSAYO-PRUEBA.FDB` en la caja principal, una segunda copia que no se había aprobado. La guía la deja solo si el dueño está de acuerdo | `pruebas-en-tienda.md` |
| ¿Cuánto disco libre se pide en la caja 2? | 10 GB, en lugar de 1, porque el POS ocupa unos 4 GB | `pruebas-en-tienda.md` |
| Los pasos de la guía que usan Control Print a mano | Sin cambiar: los puntos 5, 8 y 9 de «Qué revisar» y el «No vendida» del 7.7 los hace quien atiende la caja principal, con hojas de prueba. Es el uso normal de Control Print, no una escritura del POS. El dueño puede saltárselos si los lee de otra forma | `pruebas-en-tienda.md` |
| ¿Qué anota el registro de un PDF elegido en Edge? | Solo el tipo de error, no el mensaje: su ruta lleva la CURP en el nombre del archivo | `TramiteEnCurso.cs` |
| ¿Qué errores se enseñan tal cual? | Los que la caja escribe para la persona (`ErrorCaja`). Los del equipo pasan a un texto fijo y su motivo va al registro | `AbrirArchivos.cs`, `GuardarArchivos.cs` |
| ¿Cuándo se reintenta borrar lo de un trámite? | A los 5 y a los 30 s, y al terminar el siguiente trámite, solo sobre carpetas atoradas, nunca la de un trámite en curso; paran cuando ya no queda nada. Lo que no se pudo borrar al abrir la caja espera al siguiente trámite o a la siguiente vez que se abra, sin temporizador | `ArchivosDeTramites.cs`, `TramiteEnCurso.cs` |
| La ventana de Edge del plan B | No se cierra desde la caja porque no es suya: se pide al cajero al abrirla y al entregar. Si no la cierra, sigue abierta con los datos del cliente | `TramiteEnCurso.cs` |

### 2026-11-07: en el piloto, la base de aquí manda en los mínimos, los departamentos y la unidad

El dueño instaló el piloto en la caja 2 con la base importada de eleventa. Sobre los mínimos: «Necesito que los pongas tú en base
al análisis de la db; muchos hoy no lo tienen porque nunca pudimos hacer que funcionara del todo», «para que la lista de compra
coincida». Sobre los departamentos: «No solo repartir papelería, ajustar todos». Sobre las fracciones preguntó cómo se activan, y
las copias se quedan «igual que en eleventa» (0.8*COP). Lo de abajo cambia lo del 2026-10-24 (el inventario se llevaba en
eleventa y la lectura ponía sus mínimos cada vez).

| Tema | Decisión | Estado | Dónde |
|---|---|---|---|
| Mínimo y máximo | En el piloto los pone el POS. La lectura ya no pone `DINVMINIMO` y `DINVMAXIMO` en lo que ya está aquí; un producto nuevo de eleventa toma los suyos una vez, como la importación final. La ficha (F3) y «Productos en Excel» los cambian | Del dueño | `SincronizacionEleventa.cs`, `RegistroCatalogo.cs` |
| Departamentos | En el piloto el POS manda en el departamento de cada producto y en los departamentos mismos. La lectura no mueve lo que ya está aquí ni renombra, activa o desactiva un departamento de aquí; crea el departamento nuevo de eleventa cuando llega un producto nuevo en él, o usa el de aquí que se llama igual. F3 › Departamentos funciona en el piloto. El puente sigue escribiendo el `DEPT` de allá (`EnvioEleventa.cs`). Con la terminación del puente, el departamento baja a eleventa solo en un alta (el dueño, 2026-12-04: «Solo en altas») | Del dueño | `SincronizacionEleventa.cs`, `RegistroDepartamentos.cs` |
| Un departamento nuevo de eleventa sin productos nuevos | No se crea aquí: solo cuando llega un producto nuevo en él, para no regresar los departamentos viejos al reparto | Decidido, por revisar | `SincronizacionEleventa.cs` |
| Un producto nuevo en un departamento que aquí se desactivó | Llega ahí, con un aviso para pasarlo a otro en F3 | Decidido, por revisar | `SincronizacionEleventa.cs` |
| «Productos en Excel» en el piloto | Se importa solo el mínimo, el máximo, el departamento (también uno nuevo) y la marca de lo que ya está aquí; la vista lo dice una vez. Lo demás del archivo se ignora y un producto nuevo no se da de alta. La marca entra porque la lectura no la toca y F3 ya la cambiaba. El mayoreo no entra: sus columnas traen también las promociones de eleventa, que pone la lectura. La hoja «Presentaciones» tampoco: sus códigos y precios siguen en F3 | Lo de la marca, el mayoreo y las presentaciones: decidido, por revisar | `PlanDeImportacion.cs` |
| Pasar a granel en eleventa | Cuando eleventa pasa un producto de por pieza a granel (`TVENTA` de `U` a `D`), aquí toma la unidad de eleventa (metro, litro o pieza a granel), una vez y con un aviso. De `D` a `U` no cambia nada. Lo que la depuración pasó a otra unidad no se toca | Del dueño; lo de la depuración, decidido, por revisar | `SincronizacionEleventa.cs` |
| Cómo se sabe que ya se siguió el paso a granel | Una marca por producto en `MapeosImportacion` (`AGranelEnEleventa`), sin migración: si aquí se regresa a pieza en F3, la lectura no lo vuelve a cambiar mientras eleventa siga en `D`. Si allá regresa a `U`, la marca se quita y un nuevo paso a granel se sigue otra vez | Decidido, por revisar | `SincronizacionEleventa.cs` |
| La unidad en F3 | Se cambia entre pieza, pieza a granel, metro y litro con los mismos números, también con movimientos y también fuera del piloto. El kilo y lo que lleva conversión, en la depuración. A la pieza no se pasa con la existencia, el mínimo o el máximo con fracciones | El piloto: del dueño. Fuera del piloto: decidido, por revisar | `RegistroCatalogo.cs` |
| El sugerido de compra | Con mínimo propio, urge cuando lo disponible (la existencia y lo que viene en órdenes) está en él o debajo, aunque no se haya vendido. La meta es la mayor entre el máximo propio (sin él, el mínimo propio) y la calculada con la temporada. El máximo propio cuenta también sin mínimo propio, como en «Bajos en inventario». Sin mínimo ni máximo propios, como antes. Lo que tiene sus propios entra al cálculo aunque no se haya vendido en el año | Decidido, por revisar | `SugeridoCompra.cs`, `RegistroSugerido.cs` |
| Las copias (0.8*COP) | Sin cambio: COP llega a granel porque se vendió con fracciones, y la lectura no la regresa a pieza | Del dueño | — |

### 2026-11-08: el celular, una caja más

El dueño: el celular (la app Android, hoy su Pixel) se da de alta en el POS **como una caja**, con el alta de siempre (encontrar
la caja principal, su PIN, un nombre como «Celular de Luis»), y **baja la copia de la caja** y lo que cambia. Reemplaza lo que
proponía la app (celulares como otra clase de equipo, con llaves restringidas y una copia sin usuarios ni clientes). El
celular no abre turnos ni imprime; desde el 2026-11-22 cobra (dueño): lo cobrado entra en el turno abierto de una caja de su
sucursal, con su folio, su corte y su eleventa. La secuencia de llamadas para la app, qué guarda y qué no:
[celular como caja](celular-como-caja.md).

| Tema | Decisión | Estado | Dónde |
|---|---|---|---|
| El celular | Una caja más, sin campo nuevo ni llaves restringidas: lo distingue que nunca abre un turno | Del dueño | — |
| La copia del celular | La de la caja, sin cambios (trae usuarios con el hash del PIN y clientes) | Del dueño | `CopiaDeLaCaja.cs` |
| Lo que guarda la app de esa copia | Descarta usuarios, permisos, reglas y clientes al leerla y nunca los guarda: un PIN de 4 dígitos sale del hash en segundos si se pierde el celular. Entrar, siempre con red | Recomendado para la app, por revisar | [celular como caja](celular-como-caja.md#privacidad-decidido-por-revisar) |
| La regla de los códigos de fábrica | La de la app (2026-10-11), una vez en el núcleo, en el servicio y en la copia de las cajas: tal cual; UPC-A de 12 con 0, sin él; EAN-13 con 0, como UPC-A de 12 y de 11; UPC-E expandido. El tal cual siempre gana | Del dueño (2026-10-11) | `VariantesDeCodigo.cs`, `CodigosDeEscaneo.cs` |
| Si las variantes dan con dos productos (o dos presentaciones) | No se adivina: no se encuentra, y el servicio dice que se busque por nombre | Decidido, por revisar | `CodigosDeEscaneo.cs` |
| La simbología, sin el lector que la diga | Por el largo (12, 13 u 8 dígitos); un EAN-8 que también es UPC-E se prueba expandido | Decidido, por revisar | `VariantesDeCodigo.cs` |
| Una caja que nunca abrió turno, en el corte del día y la bitácora de red | No se avisa que no se sabe de ella ni que dejó de latir | Decidido, por revisar | `RegistroCorteDelDia.cs`, `ApiRed.cs` |
| Configuración › Cajas y los filtros de caja de los reportes | Sin cambio: el celular sale (ahí se le quita la llave si se pierde; en un filtro, dice que no hubo turnos) | Decidido, por revisar | — |
| El latido del celular | Cada 30 s mientras la app está al frente, sin lo de la bandeja; los cambios, al abrir y cuando el latido traiga otra versión | Decidido, por revisar | [celular como caja](celular-como-caja.md#5-el-latido) |
| El celular cobra (2026-11-22) | En una llamada, idempotente por el Id del ticket, con los precios y promociones del servicio; entra en el turno abierto de la caja que elija (sin elegir, la única con turno), con su folio, su corte, su inventario y su eleventa; cobra quien entró en el celular (o el cajero del turno); sin permiso nuevo (basta el alta); queda sin imprimir y en la bitácora con el celular. Cotizar es el mismo cálculo | Del dueño que cobre; los detalles, decididos, por revisar | [celular como caja](celular-como-caja.md#10-cobrar-en-el-celular-2026-11-22), `ApiCobroDelCelular.cs` |
| «La única caja» y el celular | Hoy no da de alta otros equipos, y el celular es uno: en la matriz no pasa (está como «Caja principal»); en la sucursal 2, sí | Del dueño (2026-11-08): en la sucursal no se instala nada hasta que la matriz termine el piloto; para entonces el POS ya habrá aprendido de él. Se pospone sin cambios | `ApiCajas.cs` |

### 2026-11-08: antes y después en las impresoras

La investigación del celular y el escáner (2026-11-08) concluyó que vigilar el celular no conviene y que lo que sirve es el contador
de cada impresora: una tarjeta automática «Copias o celular · N caras» en F2, y los escaneos a mano. Antes hay que medir en la tienda
qué cambia en cada impresora con cada camino (celular, copia, escaneo). Las PC de la tienda no traen `snmpwalk` ni `ipptool`, así
que `diagnosticar-impresoras` tiene un modo `--antes-y-despues` ([el paso a paso](pruebas-en-tienda.md#varias-impresoras-y-control-print-en-la-caja-principal),
punto 4). Todo **decidido, por revisar** (2026-11-08):

| Pregunta | Decisión | Dónde |
|---|---|---|
| ¿Dónde va la lógica? | En las herramientas (`src/PapeleriaPos.Herramientas/Impresoras`), no en el módulo de impresión: el `SnmpClient` del módulo solo hace GET y caminar es solo para este diagnóstico. Del módulo se usa el «st» (`EpsonSt2`) y cómo enseña un valor SNMP | `CaminataSnmp`, `LectorImpresora` |
| ¿Qué se lee en cada foto? | Las caminatas SNMP de sistema, Printer-MIB (43), Host Resources (25.3), Epson (1248) y PWG (2699), hasta 5,000 datos o 60 s por árbol; el «st» con su color y B/N; IPP Get-Printer-Attributes y Get-Jobs (terminados y pendientes, de todos); eSCL `ScannerCapabilities` y `ScannerStatus` (un 404 se anota); Web Config: `/`, `INDEX.HTML` y `PRTINFO.HTML` sin contraseña, con los números que parecen contadores y el alto de sus barras | `OpcionesFoto` |
| El intérprete de comandos de Epson (`1.3.6.1.4.1.1248.1.2.2.44`) | No se camina: ahí una pregunta ejecuta un comando (así leen y escriben la EEPROM las herramientas de reparación). Se brinca entero; el «st» se pide con un GET, como lo pide el módulo | `CaminataSnmp.ComandosEpson` |
| ¿v1 o v2c? | Primero v2c con GetBulk de 10 en 10 (menos vueltas); si no le cabe la respuesta (tooBig), de uno en uno; si no contesta v2c, v1 con GetNext. Si no contesta nada, el resto de esa foto se salta: una impresora apagada no detiene a las demás (cada una tiene además 4 min por foto) | `CaminataSnmp` |
| El certificado de la impresora | Se acepta cualquiera, solo en este diagnóstico y en un cliente HTTP que solo habla con esa impresora; 3 s para conectar y 10 s por respuesta. Si https no conecta se prueba http | `LectorImpresora.ClienteParaLaTienda` |
| ¿Se guardan los nombres de los documentos que da IPP? | **Enmascarados:** las 3 primeras letras, la extensión (dice si fue PDF o foto) y cuántas letras tenía («Factura Juan.pdf» → «Fac….pdf (16)»). Igual el usuario y el equipo que imprimió. Se enmascaran al leerlos, así que nunca llegan a los archivos. Lo de IPP no se guarda en crudo | `Ipp.Enmascarar` |
| ¿Vigilar IPP siempre? | Solo con `--vigilar-ipp` (el paso a paso lo usa): Get-Jobs cada segundo mientras se hace la acción, porque la WF-6590 no guarda los trabajos terminados (Control Print, 2026-09-26) | `AntesYDespues` |
| ¿Cada foto lee todas las impresoras? | Sí, las tres, aunque la acción sea en una: así se ve si algo se mueve donde no se esperaba. Cada acción toma su foto de antes (no reusa la de después de la anterior): lo que pase entre acciones no se le cuenta a la siguiente | `AntesYDespues` |
| La espera antes de la foto de después | 5 s después del segundo Enter (`--espera`), para que la impresora suba sus contadores | `AntesYDespues` |
| Los relojes | `sysUpTime`, la hora de IPP, el `Age` de eSCL y la hora de las alertas cambian solos: el resumen solo dice cuántos | `Cambio.EsReloj` |
| El orden de las acciones en la tienda | Primero una impresión normal desde la PC (la referencia, lo que ya mide el POS), luego el celular, las copias y al final los escaneos; todo en la WF-6590 1 y la L5590, y en la WF-6590 2 solo lo básico | Paso a paso |

Lo que decide cada resultado (de la investigación):

| Si en la tienda… | Entonces |
|---|---|
| Los contadores de color y B/N del «st» suben bien en las tres | La tarjeta automática con color/B/N por impresora |
| La L5590 no da el «st» o no separa color y B/N | En la L5590 solo el total; el cajero elige color o B/N en la tarjeta |
| Los trabajos del celular aparecen en Get-Jobs (al menos con Smart Panel) | Vale la pena marcar «Celular» con IPP, después de la tarjeta |
| No aparecen (iPrint o Smart Panel usan el 9100 o LPR) | Se queda «Copias o celular» sin distinguir |
| Aparece un contador de copias aparte (SNMP o Web Config) | La tarjeta puede decir «Copia» o «Celular» sin IPP |
| Aparece un contador de escaneos | Una revisión del día: escaneos contados contra cobrados |
| No aparece | Los escaneos, solo a mano (un producto «Escaneo») |

### 2026-11-09: el piloto con el servicio en la caja principal (el modo multicaja con el puente)

El dueño: el fin de semana del 14 se instala el POS en la PC principal, que se comunica con el eleventa de esa misma PC; la caja 2 y
el celular se conectan al POS de la principal. «Aún no se venderá en la principal, solo es para seguir el proceso que se hará una vez
terminado el piloto; la principal será quien tenga la db más actualizada, y el puente con eleventa permite mantener el inventario
actualizado.» Cómo quedó: [el modo multicaja con el puente](migracion-eleventa.md#lo-que-falta-para-el-piloto-diseño-2026-10-12-por-aprobar);
los pasos en la tienda: [guía](pruebas-en-tienda.md#el-piloto-con-el-servicio-en-la-caja-principal).

| Tema | Decisión | Estado | Dónde |
|---|---|---|---|
| Dónde vive el servicio en el piloto | En la caja principal, con el puente hablando con el Firebird de esa PC; la caja 2 pasa a «Otra caja» y el celular se da de alta ahí | Del dueño | — |
| La principal en el piloto | Tiene el POS instalado y su caja dada de alta, pero sigue vendiendo en eleventa | Del dueño | — |
| De qué caja de eleventa es cada caja del POS | `Eleventa:Cajas` en `servicio.json`, por la serie; la que no está usa `Caja` | Decidido, por revisar | `LecturaEleventa.cs` (`OpcionesEleventa`, `CajasDelPuente`) |
| Si se vende en el POS de la principal | No se impide: va a eleventa como la caja principal de allá, en su turno, y su corte lo cierra el de su eleventa. Así el día que se decida vender ahí no hay que cambiar nada | Decidido, por revisar | `EnvioVentasEleventa.cs`, `TurnosDelPiloto.cs` |
| Una caja sin su caja de eleventa | Lo que cobre espera en la bandeja (no se manda como otra caja) y su franja lo dice; no detiene a las demás | Decidido, por revisar | `EnvioVentasEleventa.cs`, `ApiCajas.cs` |
| Devolver en una caja el ticket de la otra | Como el de otro turno: en eleventa, o en la caja del POS que lo cobró. Eleventa todavía no se ha visto anotarlo | Decidido, por revisar | `ApiDevoluciones.cs` |
| La bandeja | Una fila por caja del POS: lo que una no puede mandar no detiene a la otra | Decidido, por revisar | `EnvioVentasEleventa.cs` |
| Solo efectivo, el corte en eleventa y los reportes del piloto | Siguen siendo del servicio: iguales para todas las cajas | Decidido, por revisar | — |
| El instalador | No pregunta `Cajas`: se escribe a mano en `servicio.json` (el instalador conserva lo que no pregunta). Que lo pregunte va con el instalador de la tienda. **Cambió el 2026-11-11:** en una mudanza lo escribe el instalador ([abajo](#2026-11-11-la-mudanza-de-la-base-dentro-del-instalador)); fuera de una mudanza sigue a mano | Decidido, por revisar | `plantilla-servicio.json` |

### 2026-11-11: la mudanza de la base dentro del instalador

Para pasar el servicio de la caja 2 a la caja principal, la guía eran 13 pasos a mano, con PowerShell y el Bloc de notas en las dos PC.
El dueño: «intenta que el proceso sea más simple, tal vez corriendo un solo script o incluso en el propio instalador». Quedó dentro del
instalador: **tres corridas del mismo instalador y llevar la memoria USB de una PC a la otra**, sin PowerShell, sin Bloc de notas y sin
el PIN del dueño en el instalador. En la PC que tiene la base, «Mudar la base de esta PC a otra PC» saca el **paquete de mudanza** y esa
PC deja de atender; en la PC nueva, «Traer la base de otra PC» la pone; y otra vez en la primera, «Terminar la mudanza» la deja como
«Otra caja», con su misma alta ([la página nueva](instalacion.md#la-base-de-la-tienda); los pasos en la tienda:
[guía](pruebas-en-tienda.md#el-piloto-con-el-servicio-en-la-caja-principal)).

Un primer diseño llevaba la base por la red, con un código de 6 cifras. Se cambió por la carpeta: el transporte por la red era lo único
que el CI no puede probar, y metía estados, rutas y secretos por HTTP en el servicio que hoy vende. No se puede ensayar en la tienda antes
del sábado 14: lo que no prueba el CI no está probado. Se decidió sin el dueño; todo es **decidido, por revisar** (2026-11-11). Lo
marcado **2026-11-13** salió de la revisión del cambio completo, y lo marcado **2026-11-15**, de lo que esa revisión dejó pendiente:
también sin el dueño y por revisar.

| Tema | Decisión | Estado | Dónde |
|---|---|---|---|
| Cómo viaja la base | En una carpeta, el «paquete de mudanza»: por omisión `mudanza\` junto al instalador (la memoria USB que ya va a las dos PC), con un respaldo consistente de la base, su SHA-256 y un resumen (`mudanza.txt`). No viaja por la red: la carpeta es lo que el CI puede probar entero, y la red de la principal hacia la caja 2 nunca se ha usado en la tienda | Decidido, por revisar | `mudanza-sacar` (el .exe del servicio) y el ayudante del instalador |
| Cómo se «congela» la PC de antes | Se detiene y se deshabilita su servicio de Windows antes de sacar la base, y junto a la base queda la marca `pos.db.mudada`: con ella el servicio no arranca aunque alguien lo habilite, `actualizar.ps1` y `restaurar.ps1` no hacen nada en esa PC, y desinstalar con «Borrar también los datos» se niega. Es lo que ya hacen y prueban esos scripts, sin estados en memoria. Mientras, la caja de esa PC vende con su copia y guarda lo cobrado para subirlo después | Decidido, por revisar | `instalar-pc.ps1`; el arranque del servicio |
| La clave de Firebird y el código de Control Print | No viajan: se escriben en la PC nueva, en sus casillas de siempre. Es la regla vigente: nunca a un archivo, una línea de órdenes ni un registro | Decidido, por revisar | — |
| Qué viaja de `servicio.json` | Solo una lista corta de valores del puente, nunca el archivo: `Escribir`, `Cajero`, `Puerto`, `Usuario`, los productos de impresiones y copias, los plazos y `Cajas`. Nunca rutas (`Gbak`, `CarpetaRespaldos`), la clave ni nada de fuera de `Eleventa`: un `servicio.json` ajeno no entra a un servicio que corre como sistema. **2026-11-13:** los plazos que viajan tienen tope (`Minutos` 30000; `SegundosEntreEnvios`, `SegundosMaximos` y `SegundosAlCobrar` 1000000; `DiasDeRespaldos` 100000): con uno más grande (un paquete editado a mano) el paquete está incompleto, y no tumba el servicio de la PC nueva. **2026-11-15:** la PC de antes ya no mete en el paquete un plazo que no cabe: ese no viaja (en la PC nueva queda el de siempre) y el aviso del paquete pide ponerlo a mano allá. Los topes de los dos lados los ata una prueba | Decidido, por revisar | `mudanza.txt` (`mudanza-sacar`); el ayudante (`mudanza-ver`, `escribir --mudanza`) |
| `Escribir` | El puente llega **como estaba** en la PC de antes: si ya escribía, sigue escribiendo; si solo leía, solo lee; y si estaba apagado, la página de eleventa viene en «No» y así se deja. Es el mismo puente, mudado (apagarlo dejaría a la caja 2 sin mandar a eleventa). Es el único caso en que el instalador escribe `Escribir`, y sigue sin prenderlo por su cuenta. Si llega escribiendo, ya no hay ensayo contra una copia después: cambiar la base con el puente escribiendo lo detiene. **2026-11-15:** una sola vez: en cuanto queda escrita la configuración del paquete, la PC nueva lo anota (`mudanza-configurada.txt`), y otra corrida con ese mismo paquete que encuentra su base ya puesta (el reintento de una traída a medias o, semanas después, una memoria que se quedó sin `traida.txt`: con él, ese paquete ya ni se trae) ya no vuelve a poner `Escribir`, `Cajas` ni los ajustes de allá. Es como una actualización de siempre: las páginas de Control Print y eleventa vienen con lo de esa PC (con el puente apagado, eleventa en «No»), «Instalar» revisa lo que de verdad se va a escribir y no las reglas del paquete, y la página de eleventa, «Listo para instalar» y «Cómo quedó» ya no dicen cómo llegaba el puente en el paquete. Si el dueño apagó `Escribir` después, se queda apagado | Decidido, por revisar | El ayudante (`leer`, `mudanza-revisar`, `escribir --mudanza`); `instalar-pc.ps1`; `papeleria-pos.iss`; la guía |
| `Eleventa:Cajas` | Lo escribe el instalador: cada caja de la base mudada que ya tuvo turnos queda con el número de caja de eleventa con que escribía en la PC de antes (una que no tenía número no entra, y el paquete lo avisa). `Eleventa:Caja` es solo lo que se conteste en la PC nueva; vacío, no hay caja de omisión: una caja sin número espera en la bandeja, nunca escribe como otra. Quita el paso a mano y el riesgo de cruzar las cajas. Solo con eleventa en «Sí»: si el puente llega apagado y se deja en «No», de eleventa no se escribe nada y `Cajas` sigue a mano. **2026-11-13:** después (al poner el número de la PC nueva corriendo el instalador otra vez), ese número no puede ser el de una caja de `Cajas`: la PC nueva escribiría en eleventa como esa caja | Decidido, por revisar | El ayudante (`escribir --mudanza`; `revisar`, la clave `eleventa-caja`) |
| La base de eleventa (`Base`) | Si el puente de allá estaba prendido, en la PC nueva no se puede contestar «No» ni cambiar a qué base apunta: cambiarla detendría el puente. Solo cambia `Servidor`, que pasa a `127.0.0.1` si era esta PC. Si además escribía, hace falta el `gbak.exe` de la PC nueva: sin el respaldo del día no se manda nada. **2026-11-15:** eso, hasta que queda escrita la configuración del paquete; una corrida de después con ese mismo paquete revisa como cualquier actualización (fila de `Escribir`) | Decidido, por revisar | El ayudante (`mudanza-revisar`); `papeleria-pos.iss` |
| El alta de la caja de la PC de antes | Se conserva sin PIN: el instalador comprueba que la principal contesta con la misma tienda y que conoce la llave de esa caja (la prueba de identidad de siempre), y deja en `caja.json` la dirección nueva y la llave pública del servicio nuevo. Así no se puede elegir mal la caja en el alta. Si la principal ya no conoce esa llave (se dio de alta otra PC como esa caja), la conversión solo sigue si la memoria prueba que ese paquete se trajo a esa PC, y la caja pide su alta otra vez. Si la prueba no se pudo hacer (la red), conserva el alta sin fijar la llave del servicio: la caja la aprende al conectarse | Decidido, por revisar | El ayudante (`probar --esta-caja`, `escribir --mudada-a`) |
| `pos.llave` | No se muda: la PC nueva hace la suya (la llave privada no sale de su PC). Las cajas de otras PC (hoy no hay) y los celulares se dan de alta otra vez | Decidido, por revisar | — |
| De una PC con servicio a «Otra caja» | Solo con la marca de mudanza (antes no se ofrecía): su base ya vive en otra PC. Se quita su servicio, y su base, `servicio.json`, `pos.llave` y `pos.controlprint` se apartan en `antes-de-mudar-<fecha>`, sin borrarse. **2026-11-15:** si una corrida de «Terminar» se cortó con la base ya apartada, la que repite aparta lo que falta en esa misma carpeta (no en una segunda) | Decidido, por revisar | `instalar-pc.ps1` |
| Cancelar o regresar | Antes de terminar: «Cancelar la mudanza» en la PC de antes (quita la marca y su servicio vuelve a arrancar). Es local, no tiene plazo, y se niega si en la red ya contesta otra PC con esa misma tienda: nunca dos bases vivas. Tampoco cancela, sin confirmarlo, si la memoria de la mudanza dice que la base ya se trajo (su `traida.txt`) o que ya se puso allá aunque no quedó terminado (su `puesta.txt`, **2026-11-13**) aunque esa PC no conteste: el asistente pregunta si allá ya se desinstaló con «Borrar también los datos», con «No» elegido (apagar esa PC no basta: al prenderla volvería a trabajar con esa base). Si la memoria no lo dice (no está conectada) y las dos PC no se ven por la red, no lo puede saber: por eso la guía pide desinstalar primero en la PC nueva, con «Borrar también los datos», cuando ya tiene la base, aunque haya quedado a medias. Desde que «Terminar» deja la caja apuntando a la PC nueva ya no se cancela ni se regresa: si lo que sigue no queda, el instalador lo dice y se repite hasta que quede. Después de terminar, regresar es otra mudanza en sentido contrario, con el mismo mecanismo (sin probar todavía). **2026-11-13:** «Cancelar» deja inservible el paquete (borra su `mudanza.txt` y después su base) antes de quitar la marca, así que un paquete completo siempre va con la marca; si la memoria no deja borrarlo, no cancela y dice qué hacer (cancelar con una copia del instalador, sin la memoria). Y la base no se saca si el nombre de la tienda lleva comillas o termina en diagonal: con ese nombre, al cancelar no se podría revisar si la base ya vive en otra PC. **2026-11-15:** sin la memoria, solo si la PC nueva no tiene la base: con la memoria sin dejar escribir, allá tampoco pudo quedar el aviso. Esa memoria se queda con el dueño: en cuanto deje escribir, se formatea con formato completo, y si nunca deja, se queda guardada o se destruye (se rompe la memoria, no solo la carcasa) antes de tirarla, porque aunque no deje escribir se lee entera | Decidido, por revisar | `instalar-pc.ps1`; el ayudante (`mudanza-viva`); `papeleria-pos.iss` |
| El paquete después | Al quedar bien la PC nueva, el instalador borra la base del paquete (queda como respaldo en la PC nueva y, apartada, en la de antes) y deja `traida.txt` con la dirección de la PC nueva. Menos copias de la base con los PIN, y la memoria le lleva la dirección al último paso. Ese aviso es además la prueba de que ese paquete se trajo: con la memoria puesta, «Terminar» no sigue si el paquete todavía trae su base sin él (la PC nueva puede tener una base de antes de la misma tienda, que también conoce la llave de la caja), y «Cancelar» no sigue, sin confirmarlo, si ya lo tiene. **2026-11-13:** si no puede dejar `traida.txt` en la memoria, o si allá el puente escribía y el servicio de la PC nueva no tomó esa configuración (lo reinicia una vez), no se da por traída: queda a medias y se repite. **2026-11-15:** un paquete con su `traida.txt` ya no se trae otra vez aunque todavía traiga su base (no se le pudo quitar): «Cómo quedó» y la página piden borrarla de la memoria. Y si al sacarla el paquete quedó en el disco de la PC de antes (no en la memoria), «Terminar», con la memoria que trae su `traida.txt`, borra esa copia | Decidido, por revisar | `instalar-pc.ps1`; el ayudante (`mudanza-ver`); `papeleria-pos.iss` |
| Traer encima de una base | Sin tienda (o un `pos.db` que quedó de antes, sin servicio): se aparta sola, nunca se borra. Con tienda: solo confirmando (pregunta, con «No» elegido). Un paquete que ya se trajo no se trae otra vez: el segundo intento solo termina lo que faltó. Para que el sábado no se atore, sin pisar nada sin avisar. **2026-11-15:** si la PC nueva ya tiene el servicio y su puente ya escribe, no se trae ni confirmándolo cuando ese puente, al arrancar con la base que llega y antes de que quede su configuración, escribiría lo de una caja como otra caja de eleventa, o en otra base con algo pendiente o por revisar: primero se apaga ese puente con el instructivo. En la PC nueva sin servicio (la del sábado) no aplica | Decidido, por revisar | El ayudante (`mudanza-revisar`); `restaurar.ps1` |
| Cómo se sabe que es «la misma base» | No hay un identificador guardado en la base (el `base` de `api/estado` cambia en cada arranque). Cada cosa con lo suyo: el paquete lleva su propio número, que identifica esa mudanza (está en `mudanza.txt`, en la marca, en `traida.txt` y en la nota `mudanza-puesta.txt` de la PC nueva); la tienda se compara por los nombres de sus sucursales, que solo sirve para negar («esa PC tiene otra tienda») y para ver otra PC viva con esa tienda; y la identidad fuerte es la prueba con la llave de la caja | Decidido, por revisar | El ayudante |
| La página «La base de la tienda» | No adivina el caso preguntándole al servicio: enseña las opciones, y la revisión decide si se puede. «Traer la base de otra PC» sale siempre, también en una PC que ya tiene el servicio, para poder repetir después de un intento que falló; viene elegida sola con un paquete bueno junto al instalador y la PC sin servicio, o si a esa PC ya se le puso la base de ese paquete y su caja todavía no tiene alta (quedó a medias; **2026-11-15:** con el alta, la mudanza ya terminó: no viene elegida, y la nota dice que esa base ya se puso y que se borre de la memoria). Después de un intento que instaló el programa y no trajo la base no viene elegida: la nota avisa que ahí hay un paquete, y la guía pide elegirla | Decidido, por revisar | `papeleria-pos.iss` |
| Si se va la luz a media corrida | Cada corrida se puede repetir. Al sacar, la marca queda antes que el resumen del paquete (`mudanza.txt`): nunca hay un paquete completo con la PC de antes sin marca; lo que queda es un paquete incompleto, que se cancela y se saca otra vez. Al traer, primero la base y hasta el final la configuración del puente: nunca el puente prendido sobre una base vacía, y la nota `mudanza-puesta.txt` evita traerla dos veces. Al terminar, primero lo que se puede deshacer, y la marca se aparta al final; si se corta con la caja ya apuntando a la PC nueva, el instalador lo dice («No se terminó la mudanza: …») y solo queda repetirlo. Si la luz se va entre deshabilitar el servicio y dejar la marca (menos de un minuto), el servicio queda deshabilitado: la nota `mudanza-sacando.txt`, que el instalador deja mientras saca la base, hace que la corrida siguiente lo vuelva a dejar automático y en marcha (**cambió el 2026-11-13:** antes era a mano, en Servicios; ahora solo si esa nota no se pudo dejar). **2026-11-13**, en la guía: si la luz se va en la PC nueva mientras se pone la base, su servicio puede quedar deshabilitado, y al repetir el instalador dice que el servicio de esa PC no contesta; entonces se pone en Automático y se inicia a mano en Servicios, y el instalador otra vez (si aun así no contesta, se regresa). Salvo que «Cómo quedó» ya haya dicho que la base «pudo quedar a medio mover»: entonces el servicio quedó deshabilitado a propósito, no se arranca a mano, y se regresa (primero se desinstala la PC nueva con «Borrar también los datos», después se cancela en la de antes) | Decidido, por revisar | `MudanzaDeLaBase.cs`; `instalar-pc.ps1`; `restaurar.ps1`; la guía |
| Las altas de la caja de la principal y del celular | Al final, después de convertir la caja de la PC de antes: en el alta de la principal la lista ofrece la caja mudada, y elegirla le quitaría su llave. Para «Caja nueva», la pantalla del alta ya no propone un nombre que ya existe | Decidido, por revisar | La guía; `ConfigurarCaja.razor` |
| Los 13 pasos a mano | Se quedan como plan B, de principio a fin y con la caja del POS cerrada; nunca como continuación de una mudanza a medias, porque borraría lo cobrado con la copia | Decidido, por revisar | La guía |
| De dónde sale el instalador del día (**2026-11-13**) | De una corrida de «Instalador de prueba» lanzada con «Run workflow» sobre `main` que terminó entera en verde: `instalador` (con todas las pruebas), `instalador-en-windows` y `mudanza-en-windows`. El artefacto se puede bajar en cuanto termina `instalador`, antes que los otros dos, y no se da por bueno hasta que pasaron los tres; en la memoria va solo ese `.exe`. Si `mudanza-en-windows` no queda en verde, ese día no hay mudanza con el instalador: se pospone o, si el dueño decide seguir, plan B. **2026-11-15:** cualquier instalación, también de una corrida «Run workflow» sobre `main`, con `instalador` e `instalador-en-windows` en verde ([antes de empezar](instalacion.md#antes-de-empezar)): las corridas de un PR no corren las pruebas en ese flujo | Decidido, por revisar | La guía; `docs/instalacion.md` |

Lo que se respeta sin cambio: el instalador nunca prende `Escribir` por su cuenta; nada de secretos en archivos, líneas de órdenes ni
registros; `pos.llave` no viaja; en la tienda, siempre con el asistente a la vista (sin preguntar es solo para el CI); y las pruebas en
la tienda, solo sábado y domingo.

Con esto queda hecho:

- **El instalador escribe `Eleventa:Cajas`** en una mudanza (era a mano: [2026-11-09](#2026-11-09-el-piloto-con-el-servicio-en-la-caja-principal-el-modo-multicaja-con-el-puente)).
- **Una PC con el servicio pasa a «Otra caja»,** solo con la marca de mudanza (no se ofrecía: «¿Qué se puede cambiar de lo que es una
  PC?», 2026-10-31).
- **La caja de la PC de antes conserva su alta sin PIN** (con el cambio de PC de la caja principal, cada caja se daba de alta otra vez:
  «La llave propia de la caja principal», 2026-10-17).
- **La guía de la tienda** pasó de los 13 pasos a mano a las tres corridas, con qué se ve en cada pantalla y qué hacer si algo falla.
- **Lo prueban** las pruebas de siempre, sin Windows, con bases de prueba y el servicio de verdad en memoria (una base con su caja,
  sus ventas y lo pendiente del puente: se saca, se revisa su paquete, se pone en un segundo servicio y este conoce la llave de la
  caja; y la caja de verdad, que cobró con su copia mientras tanto, le sube lo suyo sin pedir alta, aunque al terminar no haya
  llegado la prueba de identidad), y el CI en Windows con el instalador de verdad y sin preguntar (el trabajo
  «mudanza-en-windows»: sacar, cancelar, sacar, terminar y traer; [qué revisa](instalacion.md#cómo-está-hecho)).
- **Falta hacerla en la tienda.** Lo que el CI no ve: la memoria USB de verdad, dos PC de verdad (en un solo equipo, la llave cifrada
  para la PC se abre igual en las dos «PC», y ahí se termina antes de traer), el eleventa real con el puente llegando escribiendo,
  que se vaya la luz a media corrida, y las páginas como se ven en Windows.
- **Lo que las revisiones del 13 y del 15 dejaron para después** está en [Recomendaciones](#recomendaciones), pospuesto el
  2026-11-15.

### 2026-11-20: «Salir» y «Venta de hoy» (el corte más claro)

La [propuesta](propuestas/corte-y-salir.md), aprobada por el dueño el 2026-11-20, en dos PR: Reportes abre siempre en «Venta de
hoy», con lo que era «Corte › Del día» y el historial de cortes; y el botón «Salir» (Ctrl+S) en lugar de la pestaña «Corte» y del
menú del nombre. Lo decidió el dueño:

- **El cajero cierra su propio turno,** a ciegas (sin ver cuánto debería haber hasta cerrarlo). «Hacer el corte de un turno» se
  llama ahora «Hacer el corte del turno de otro» y queda solo para el turno de otro cajero. Reemplaza «Solo con el permiso»
  (2026-10-17). El servicio lo revisa: el corte X con lo esperado ya no sale antes de cerrar para quien no ve el corte del día.
- **PIN para cerrar el turno: decidido por el dueño el 2026-11-20, provisional. Se evaluarán los resultados durante el piloto para
  decidir si se queda.** Quien cierra escribe lo contado y confirma con su PIN (el de quien entró; en el turno de otro, el de quien
  tiene el permiso). El servicio lo revisa con los mismos intentos y esperas que la entrada; sin conexión, contra la copia, como la
  entrada.

Lo demás de la propuesta se decidió sin el dueño y queda por revisar (la tabla «Decidido sin el dueño» de la propuesta): el nombre
«Salir», que abra directo en lo contado, Ctrl+S, quitar el menú del nombre, «Listo» a «¿Quién atiende?», Reportes siempre en Hoy,
el corte del día y el historial en Reportes, la pestaña con cualquiera de los tres permisos y «Reportes, sin abrir turno».

### 2026-11-21: el ticket limpio y configurable

Lo pidió el dueño el 2026-11-21 (detalle en [fase 1, ticket](fase-1-caja.md#limpio-y-configurable-dueño-2026-11-21)):

- **Sin frases que no son para el cliente:** ni el IVA, ni «Mayoreo desde …» (sale «Ahorro por mayoreo»), ni los privilegios junto
  al cliente, ni «se confirma al volver» (sale «(saldo por confirmar)»). Hecho.
- **Nombres con mayúsculas** en cada palabra, prendido por omisión, solo en lo impreso. Las reglas del español (palabras chicas,
  unidades, siglas, lo escrito a propósito): decidido, por revisar.
- **Cómo sale**, en Configuración › Ticket: letra A o B, normal o alta, renglones juntos, normales o separados, total resaltado,
  quién atendió y lo que se ahorró, todo con el teclado (Tab, Enter o Espacio, flechas). Hecho; los puntos del interlineado y la
  letra B en la POS-8360: por revisar en la tienda. Sin 58 mm (la impresora es de 80): decidido, por revisar.

### 2026-11-16: los ajustes que pidió el dueño

Nueve ajustes del dueño, cada uno con su PR (los fusiona él). Lo marcado «decidido, por revisar» se decidió sin él.

| Pedido | Qué quedó | Estado | PR |
|---|---|---|---|
| La × de Windows todavía cierra la caja | No era otra ventana ni Alt+F4: el #162 (la ventana sin barra, la × minimiza, «Cerrar la caja» en el corte) se fusionó a la rama del #159 después de que esta ya estaba en `main`, y nunca llegó. Se rescató entero, con la familia desplegada y Ctrl+Enter | Hecho; la ventana solo se ve en Windows | #175 |
| Papel de impresiones: su margen y su producto | Cada papel con «Margen» (o «Cobra por hoja», que lo pasa a %) y su «Producto del inventario»: al cobrar, baja con las hojas (consumo del servicio) y regresa si se cancela. Con un departamento que empieza con «Papel» (sin «Papelería»), solo sus productos | Hecho; reconocer el departamento de papel por su nombre: decidido, por revisar | #178 |
| Crear un producto: departamento ahí mismo | «Nuevo departamento» bajo su lista lo da de alta y deja el producto en él | Hecho | #177 |
| Marca: sugerencias | Las marcas ya capturadas que se parecen salen como botones al escribir (el datalist de antes casi no se veía: de eleventa no llegan marcas) | Hecho | #177 |
| ¿Existe la casilla del costo? | No existía: solo se veía el costo promedio de una variante ya guardada. Ahora «Costo de cada pieza» en cada variante, para quien ve los costos; cuenta como el último costo (tabla `CostosCapturados`), sin tocar la existencia. En el piloto, el de un producto de eleventa se cambia allá | Hecho | #177 |
| Variante nueva con lo de la primera | Unidad, presentaciones (sin códigos), precios, mínimo, máximo y costo; el nombre en blanco | Hecho | #177 |
| Cada presentación con su margen | Columna «Margen (%)» en cada precio (quien ve el margen): escribirlo pone el precio (a los siguientes 50 centavos); un precio propio de una presentación usa el costo de lo que contiene. El margen no se guarda: sale del precio y el costo | Hecho; no guardarlo: decidido, por revisar | #177 |
| «Administrar mínimos» | Interruptor en Configuración › Inventario (apagado por omisión; lo cambia quien tiene «Órdenes y sugerido de compra»; queda en la bitácora). Ya existían el mínimo y el máximo propios por variante (2026-10-17) y el sugerido por lo que se vende. Prendido, el sugerido usa también cómo se compra: cada producto cubre cada cuánto se surte (la mediana de los días entre sus compras cerradas y «Agregar inventario» del último año, con al menos 3, de 7 a 60 días; si no, la cobertura general), con la columna «Se surte cada». «Bajos en inventario» usa ese mínimo en lo que se vende y no tiene mínimo propio. En el piloto las compras se capturan en eleventa: casi todos los productos se quedarán con la cobertura general hasta juntar 3 entradas aquí | Hecho; todo el diseño: decidido, por revisar. Pospuesto a «Recomendaciones»: «Guardar como mínimos» desde el sugerido | #179 |
| Temporadas en F3: ¿modificarlas? | Hoy F3 › Temporadas solo empieza, imprime y termina; el nombre, las fechas y los lugares estaban solo en Configuración › Mostrador y temporadas. Ahora «Modificar las temporadas» trae eso a F3 mismo | Hecho (propuesta aplicada: decidido, por revisar) | #177 |
| F1 después de agregar un producto | Desde la venta F1 sí regresaba. En «Productos e inventario, sin abrir turno» (o «sin cortar») no había F1 ni pestaña «Venta». Ahora F1 y «Venta» regresan a abrir el turno (o al turno de otro); con la ficha cambiada, primero su aviso | Hecho | #176 |
| Abrir turno con Enter | Sin fondo sugerido, Enter con el campo vacío abre con $0 | Hecho | #176 |
| Descuento (Ctrl+D) con precio objetivo | «Precio final ($)»: en cuánto queda el renglón o el ticket; el descuento es la diferencia, con las mismas autorizaciones | Hecho | #176 |
| Corte: lo que debería haber | En «Efectivo contado», quien tiene «Ver y cerrar el corte del día» ve cuánto debería haber y si sobra o falta. Los demás, a ciegas. No hay un permiso nuevo: quien ve el corte del día ya ve lo esperado de cada turno | Hecho; usar ese permiso: decidido, por revisar | #176 |

### 2026-11-21: la venta solo con el teclado (descuento, «Salir de …», el cobro y minimizar)

El dueño: «toda la interfaz se debe poder usar solo con el teclado». Lo marcado «por revisar» se decidió sin él.

| Pedido | Qué quedó | Estado |
|---|---|---|
| Descuento: quien tiene el permiso no escribe el motivo | Con el descuento en «Puede», dentro de su límite y sin que su permiso pida motivo, el motivo es opcional («Motivo (opcional hasta 10 %)») y Enter aplica. Lo que pide autorización lleva motivo, como siempre: lo revisan la pantalla, el servicio (`RevisarDescuentosAsync`) y la caja sin conexión (`Permisos.DescuentoSinMotivo`). En la bitácora, «sin motivo» | Hecho; «tener el permiso» = poder darlo sin autorización: por revisar |
| Descuento: «Precio final» primero y con el teclado | Los modos van «Precio final ($)», «Monto ($)», «Porcentaje (%)»; abre en «Precio final». ↑ ↓ en «Cuánto» o en «Motivo» cambian el modo (y ← → con el cursor en los modos, que ahora son botones de opción) | Hecho; las teclas ↑ ↓: por revisar |
| Dos botones que hacían lo mismo | Uno solo, «Salir de Ana» con la hora del turno y `Ctrl+S` (id `boton-salir`); sin vender, «Salir de Ana · sin vender» (Ctrl+S o Ctrl+U), sin el menú de antes | Hecho |
| El cobro (F12) con el teclado | Con el cursor en el cobro: Alt+T tarjeta, Alt+R transferencia, Alt+C crédito o saldo a favor (otra vez la misma tecla la quita), F4 la nota, Alt+S «sin ticket»; cada botón dice su tecla. F12 o Enter cobra, sin confirmar nada más | Hecho; las letras: por revisar |
| «Cobrar sin imprimir el ticket» | Permiso nuevo (Venta, solo «Puede» o «No»; el dueño «Puede», los demás «No»). Alt+S lo pone; la venta queda «sin imprimir» (su primera impresión, en «Ventas del día», no pide motivo) y en la bitácora. Lo fiado siempre lleva ticket: con crédito no se cobra así. Sin conexión, el ticket se ofrece (Ctrl+I), como «No imprimirlo» | Hecho; rechazar con crédito: por revisar |
| Minimizar la caja (la ventana no tiene barra de título) | «–» junto a «Salir de …» en la venta y las páginas, en «¿Quién atiende?», al abrir el turno y en el turno de otro; Ctrl+Shift+M (también en «/»); en «Salir», «Minimizar la caja» arriba, también con el turno cerrado. Solo en la caja de Windows | Hecho; probar en Windows |

### 2026-11-21: inventario desde el alta y «Agregar inventario» con el teclado

Siete pedidos del dueño (rama `inventario/desde-el-alta`). Regla del dueño: toda la interfaz se usa solo con el teclado; cada
cambio tiene su prueba que lo maneja solo con teclas. Lo marcado «por revisar» se decidió sin él.

| Pedido | Qué quedó | Estado |
|---|---|---|
| Dar inventario al crear el producto (eleventa: «Hay») | En Productos › «Nuevo producto», debajo del precio, «¿Cuántas hay?»; con varias variantes, una casilla por cada una en «Inventario» (se abre al marcar «viene en varios…»). Al guardar entra como un «Agregar inventario» (su entrada, su movimiento del kardex «Agregar inventario», la bitácora y la versión de las existencias), al costo escrito en «Lo que te cuesta»; quien ve los costos tiene que escribirlo si escribe cuántas hay (como en «Agregar inventario» de un producto sin costo); quien no los ve, entra al de ahora ($0 en uno nuevo). Vacío o 0: sin inventario. Solo de mercancía, de una variante nueva, para quien edita el catálogo y tiene «Agregar inventario» en «Puede» (sin él, la casilla no sale). En el piloto con eleventa no sale (una nota lo dice) y el servicio lo rechaza: ahí el inventario se lleva allá, también el de lo dado de alta aquí (`TrastiendaEnElPiloto`) | Hecho; dónde va la casilla y que pida el costo: por revisar |
| Una llamada o dos | Una: `VarianteFichaDto.HayMilesimas` en el mismo `POST api/catalogo/productos`. `RegistroCatalogo.GuardarAsync` revisa el permiso y el piloto antes de guardar nada y, en una transacción, guarda el alta y llama a la misma lógica de «Agregar inventario» (`RegistroAgregarInventario.AlDarDeAltaAsync`, que comparte las revisiones y el asiento con `AgregarAsync`): se guardan los dos o ninguno. Con dos llamadas, un corte de red entre ellas dejaba el producto sin su inventario y sin saberlo | Hecho; decidido, por revisar |
| Enter en la ficha | El del precio pasa a «¿Cuántas hay?» (si sale) y el de ahí a «Guardar», vacía también (es opcional); Ctrl+Enter guarda desde cualquier casilla, como antes | Hecho; por revisar |
| «Agregar inventario», la primera de Inventario (F4) | La primera tarjeta, antes de «Recibir mercancía»; al abrir Inventario el cursor ya está en ella y Enter la abre. No se abre sola: las demás tareas quedan a un Tab | Hecho; no abrirla sola: por revisar |
| F10 en el código de «Agregar inventario» | Abre «Buscar por nombre» (`ElegirProducto`, la misma búsqueda del botón) con lo que estaba escrito en el código; ↑ ↓ y Enter eligen y llenan el producto, con el cursor en «Cuántos llegaron». Si ya estaba abierta, F10 solo pone ahí el cursor. caja.js deja F10 al campo con `data-f10` (las demás F siguen yendo a la pantalla); como `ElegirProducto` es el mismo en las demás tareas (mermas, ajustes, abrir un paquete, compras, etiquetas, hoja de códigos), ahí también | Hecho; F10 en todas las tareas con código: por revisar |
| Enter de «Cuántos llegaron» al costo | Quien ve los costos: Enter en «Cuántos llegaron» revisa la cantidad y pasa a «Costo de cada pieza» (con el costo seleccionado); Enter ahí agrega. Quien no ve los costos: Enter en «Cuántos llegaron» agrega, como antes. Un código escaneado en esos campos sigue siendo el siguiente producto | Hecho |
| Enter en el título de una sección de la ficha | En «Nuevo producto» (y al editar), Enter en el título de «Inventario», «Mayoreo y cajas», «Colores, tamaños…» u «Otros datos» la abre y el cursor va a su primer campo que se puede escribir (sin lo desactivado de eleventa ni lo que no sale por los permisos; con varias, en «Inventario», «¿Cuántas hay?» del primero; en «Mayoreo y cajas» sin nada, «+ Agregar mayoreo»). Abierta, Enter no la cierra: lleva al primer campo. Se cierra con Espacio en su título (lo del navegador). Enter en el último campo de una sección pasa al título de la siguiente, o a «Guardar». El Enter del lector en una casilla de código no salta (caja.js, `data-seccion`) | Hecho; cerrar con Espacio: por revisar |
| «+ Nuevo departamento…» en la lista | La primera opción de la lista del departamento, para quien edita el catálogo (el enlace de abajo se quitó; su prueba usa ahora la opción). Elegirla (↑ ↓, o el ratón) deja el producto sin departamento y abre el nombre con el cursor ahí; Enter (o «Crear y usarlo») lo crea y deja el producto en él, con el cursor en la marca; Esc (o «Cancelar») regresa al que tenía. Nunca se guarda: sin terminarlo, guardar dice «Elige el departamento.». En el piloto se crean aquí (los departamentos son de aquí) y el aviso lo dice. caja.js deja Esc a ese campo (`data-esc`) en lugar de cerrar la ficha. Con las flechas en la lista cerrada, pasar por la opción la abre (Chromium cambia el valor con cada flecha) | Hecho; quitar el enlace y lo de las flechas: por revisar |
| Guardar un nuevo y dar de alta otro | Guardar (o Ctrl+Enter) un nuevo que se guardó bien deja otra ficha vacía (otra llave) con el cursor en el código, el aviso «Se guardó «…». Ya puedes dar de alta otro.» (con lo que entró al inventario) y «Abrirlo». Se quedan el departamento y la marca del anterior (no cuentan como cambios sin guardar). La lista se lee otra vez. Si no se guardó, la ficha se queda con lo escrito y su error. Al editar uno que ya existe, como antes | Hecho; dejar el departamento y la marca: por revisar |


### 2026-11-22: los folios sin letra

Regla del dueño («recuerda»): los folios, de preferencia sin letra. Si la caja principal contesta (el servicio registra la venta en
línea), el ticket sale sin letra; la caja principal ni siquiera lleva letra, porque siempre se contesta a sí misma. La letra solo sirve
para lo que una caja secundaria cobra sin conexión (rama `caja/folios-sin-letra`; [arquitectura](arquitectura.md)).

| Pedido | Qué quedó | Estado |
|---|---|---|
| En línea, sin letra | `RegistroCaja` le da a toda venta en línea la serie vacía y el folio de un solo consecutivo por sucursal (`folio:{sucursal}:` en `Secuencias`), cobre la caja que cobre. El ticket y las pantallas dicen `000123`, sin «-» (`Folios.Texto`) | Hecho |
| Por sucursal, no global | Como todo lo demás de la caja (el índice único de `Ventas` y las secuencias ya eran por sucursal, y cada sucursal tiene su eleventa); con dos sucursales en una misma base, cada una sigue el suyo | Decidido, por revisar |
| Dónde empieza | El primer folio sin letra sigue después del más alto que ya hubo en la sucursal, de cualquier serie (y del que una caja avisó que usó sin conexión): un número nunca es a la vez sin letra y de antes. En la sucursal 2, después del último de las pruebas del fin de semana | Decidido, por revisar |
| La caja principal sin letra | La migración `FoliosSinLetra` deja sin letra a la caja marcada como principal (una por sucursal; se puede correr otra vez). Al arrancar, el servicio deja sin letra a la caja dada de alta desde su misma PC (`PrincipalSinLetra`: la de la sucursal 2, dada de alta como «Caja nueva» con la serie A). «Tienda nueva» ya no pregunta la serie, y «Caja nueva» en la PC del servicio, sin caja principal, tampoco: es la principal | Hecho |
| Las secundarias | Su letra («Letra sin conexión» en el alta; «Configuración › Cajas» dice «Sin letra» en la principal) solo va en lo que cobran sin conexión, con su consecutivo, que lo de en línea no mueve. Se propone desde la B y no se acepta una letra que ya salió en tickets de antes (la A de la principal) | Hecho |
| La principal sin conexión | Si se queda sin su servicio, sigue el consecutivo sin letra (no hay otro). Si mientras tanto otra caja cobró en línea ese número, toma uno 1000 más adelante y su nota dice con cuál salió el ticket, como ya pasaba con letra | Decidido, por revisar |
| Lo de antes | No se renumera: `A-004812` sigue así en el ticket, los reportes, Excel y la búsqueda | Hecho |
| Buscar | «4812», «004812», «A-004812» y «a4812»; «-004812» es solo el sin letra. En el piloto, solo el número es primero el folio de eleventa y luego el sin letra; si hay de los dos, «Devolver o cancelar» enseña los dos, con su hora y su total. En la venta, un folio sin letra se abre con «-» adelante (`-000118`): solo el número es un código | Hecho; el guion: por revisar |
| El puente con eleventa | La principal va en `Eleventa:Cajas` con la clave `Principal` (la mudanza la escribe así); sin `Cajas`, como hoy, con `Eleventa:Caja`. Una configuración multicaja de antes con la letra de la principal (`"A"`) se cambia a mano a `"Principal"`; en la sucursal 2 no hay `Cajas` | Por revisar |

### 2026-11-22: precio y descuento en una sola ventana, el porcentaje y F1/F2 en el cobro

Cuatro pedidos del dueño (rama `venta/descuento-y-cobro-f1-f2`). Todo con el teclado, con su prueba que solo usa teclas (salvo el
clic en «Quitar» de la fila, que con el teclado no se puede con una ventana abierta). Lo marcado «por revisar» se decidió sin él.

| Pedido | Qué quedó | Estado |
|---|---|---|
| El porcentaje junto a «−$X» | En el renglón: «Descuento −$5.00 (10 %) · motivo» (el escrito en porcentaje, o el que sale del monto). En el total: «Descuentos −$10.00 (10 %)», sobre el total del ticket sin descuentos (con las impresiones). En el ticket impreso: «Descuento 8.3 %» bajo cada renglón (antes solo si era en porcentaje) y «Descuentos: -$10.00 (10 %)» antes de «Usted ahorró»; con «Lo que se ahorró» apagado no sale nada, como lo demás de #189. Un decimal, sin «.0» (`PorcentajeDelDescuento`) | Hecho; el del ticket sobre el total con las impresiones y la línea nueva en el impreso: por revisar |
| La ventana del descuento se quedaba abierta sin su producto | Si su renglón se va del ticket (se quita con «Quitar» de la fila), o el ticket ya no es el mismo (se cobró, se puso en espera, se retomó otro) o se vació, se cierra y dice «Se cerró «Precio y descuento»: «…» ya no está en el ticket». Lo que esperaba autorización no se queda. No pasa a otro renglón | Hecho; cerrar en lugar de cambiar de renglón: por revisar |
| «Cambiar precio» y «Descuento» en una ventana | Una sola, «Precio y descuento» (Ctrl+D y Ctrl+E la abren; en «/», «Cambiar precio o descuento»; en la fila, un solo botón). «Precio final» más bajo, o en monto o porcentaje, es descuento, como siempre (su permiso, su límite, su motivo). Más alto, sube el precio del artículo: es «Cambiar precio» (su permiso y su autorización, la del dueño, sin motivo), queda como precio cambiado con el de lista aparte y sin descuento (`Venta.SubirPrecio`), y el servicio y la caja sin conexión lo revisan y lo anotan en la bitácora como «Cambiar precio»: los reportes y el margen lo ven como precio. Con varias piezas, el precio de cada una sale al centavo. El artículo común y todo el ticket solo bajan. La ventana de Ctrl+E de antes (`CambiarPrecio.razor`) ya no está | Hecho; bajar el precio ya siempre es descuento (antes Ctrl+E también bajaba como precio), Ctrl+E igual a Ctrl+D y las impresiones sin subir: por revisar |
| F1 y F2 al cobrar | Con el cursor en el cobro (después de F12): F1 vende e imprime el ticket, F2 vende sin imprimirlo (permiso «Cobrar sin imprimir el ticket»; sin él lo dice y no cobra). Sin segunda confirmación ni tope del cambio. Enter y F12 siguen cobrando con ticket; Alt+S, que ponía y quitaba «Sin ticket», ahora es lo mismo que F2. caja.js las manda como «F1-cobro» y «F2-cobro»: no abren la venta ni las impresiones. Los botones dicen su tecla: «Cobrar … F1» y, con el permiso, «Sin ticket F2» debajo | Hecho; Alt+S como F2 y Enter/F12 con ticket: por revisar |

### 2026-11-22: tickets en espera con nombre, el menú de F5 y el aviso del ticket del celular

Tres pedidos del dueño (rama `venta/tickets-en-espera`). Todo con el teclado; cada cosa con su prueba que la maneja solo con teclas.
Lo marcado «por revisar» se decidió sin él.

| Pedido | Qué quedó | Estado |
|---|---|---|
| F6: ponerle nombre al ticket | F6 aparta el ticket y el cursor va a su ficha, junto a «Poner en espera», con un campo de hasta 15 caracteres (`TicketsEnEspera.MaximoNombre`). Enter lo deja; vacío, sin nombre, como antes. Esc lo deja en espera sin nombre. Cualquier otra tecla, salir del campo o un escaneo dejan lo escrito y siguen (el código del lector, de teclado o por puerto, va al cuadro de captura: caja.js, `data-nombre-espera`); Supr ahí no borra un renglón. La ficha enseña lo que cabe (unos 9 caracteres); al pasar el mouse o con el cursor en ella el nombre se desliza para enseñar lo demás (con «menos movimiento» en Windows, se ve completo sin deslizar). Mientras se nombra, la ficha se ve aunque fuera para «Más» | Hecho; Esc = sin nombre y «otra tecla deja lo escrito»: por revisar |
| Que el nombre se guarde | Va con el ticket en la espera de la caja (`TicketGuardado.Nombre`, en el JSON de la clave «espera» de `Ajustes` de `caja-local.db`). No lleva migración: lo guardado antes vuelve sin nombre y una caja de antes lo ignora. Sobrevive a cerrar la caja, a un apagón y a cambiar de usuario, como la espera | Hecho |
| F5: un menú para elegir | Con dos o más en espera, F5 abre un menú con todos, en orden de llegada, con el que lleva más tiempo ya elegido (F5 y Enter hacen lo de antes): el nombre completo (o el celular, o «Ticket de las 13:05»), la hora, cuántos productos distintos lleva (un producto en dos presentaciones es uno; «1 producto») y el total. ↑ ↓ (y F5, y Tab) eligen, Enter retoma, Esc cierra y regresa al cuadro. Con uno solo, F5 lo retoma directo, como antes. Los del celular salen con su ícono y su nombre | Hecho; F5 con uno solo retoma directo: por revisar |
| No se vio cuando llegó el ticket del celular | La causa: el brillo de la ficha que #190 dejó pendiente nunca se hizo, y el único aviso era el renglón de avisos de la venta (gris, abajo del cuadro): con Productos, Inventario, Clientes o Reportes abierto la venta está oculta y no se ve; el siguiente escaneo lo reemplaza; y con 3 fichas o más el ticket nuevo caía en «Más» sin nada que lo distinguiera. Ahora: su ficha (o «Más», si va ahí) brilla unos segundos (6 s), y abajo a la izquierda sale un aviso que no detiene nada, 8 s, en la venta y en cualquier página: «Llegó un ticket de Celular de Luis · 4 art. · $94.00 · F5 para elegirlo». Si llegó con una página abierta, la ficha brilla al volver a la venta. Sin sonido (decisión del dueño: sin sonidos). Con «menos movimiento», el brillo queda fijo, sin latir | Hecho; dónde va el aviso y cuánto dura: por revisar |
| F5 desde una página | Lleva a la venta y ahí hace lo de F5 (el aviso lo dice en cualquier página) | Hecho; por revisar |

### 2026-11-26: «Salir» al entrar, el menú de F5 en su lugar (y borrar desde él) y «Ventas del día» junto al cliente

Tres pedidos del dueño después de probar el instalador en Windows (rama `caja/salir-f5-ventas`). Todo con el teclado, cada cosa con
su prueba. Lo marcado «por revisar» se decidió sin él.

| Pedido | Qué quedó | Estado |
|---|---|---|
| «Salir» en «¿Quién atiende?» | Arriba a la derecha, donde en la venta va «Salir de …» y junto a «–»: «Salir» cierra el programa sin haber entrado (`IVentanaDeLaCaja.Cerrar`, lo mismo que «Cerrar la caja» del corte, con lo que la ventana pregunta al cerrar). Ctrl+S, como «Salir» en la venta. Sin confirmación (por revisar). Solo en la caja de Windows: en el navegador no hay ventana que cerrar | Hecho |
| F5 «hace como pantalla completa» y los nombres salen abajo | La causa: el menú de F5 se dibuja dentro de `.vn-espera` con `position: absolute; top: calc(100% + 4px)`, pero `.vn-espera` no tenía `position: relative` (sí la tenía `.vn-mas-espera`, la de «Más», de donde se copió el estilo). Su ancla era el primer padre con posición, toda la columna del ticket (`.vn-izq`): el menú salía debajo de la pantalla y, al llevarle el cursor, el navegador recorría la página entera hacia arriba para enseñarlo (se iba la barra de arriba; eso era la «animación»). F5 no recargaba: caja.js la detiene y el WebView2 no tiene las teclas del navegador. Arreglo: `.vn-espera { position: relative }`; el menú queda pegado bajo las fichas de la espera y nada se mueve | Hecho |
| Borrar tickets en espera desde el menú de F5 | Una × en cada renglón y Supr sobre el elegido. Pregunta en el mismo renglón («¿Borrar este ticket? Enter lo borra · Esc no»): Enter (o «Borrar») lo borra, Esc (o un clic en el renglón) no. Con el permiso de «Quitar un producto» (sin él no hay × ni Supr) y un renglón en la bitácora con lo que llevaba, como «Eliminar este ticket» de «/». No se borra uno que no se sabe si quedó cobrado. El menú sigue abierto con los que quedan. Con un solo ticket en espera F5 lo sigue retomando directo: para borrarlo, se retoma y «/eliminar» (por revisar) | Hecho |
| «Ventas del día» junto a «Público en general» | Un enlace a la izquierda de la flecha del cliente, con su tecla nueva, Ctrl+H (no tenía; las F están todas ocupadas; por revisar). Ctrl+H la abre y la cierra; también sale en «/» y en Configuración › Teclas | Hecho |

### 2026-11-22: «Ventas del día» como la devolución (los tickets del día, por caja y solo los tuyos)

El dueño: «similar a como hoy se muestra la ventana cuando das en devoluciones, agrega ventas del día donde se muestran todos
los tickets de hoy; ahí puedes elegir qué día ver; si tienes el permiso puedes ver todo, si no solo los tuyos; además va por
cajas» (rama `venta/ventas-del-dia`). Regla del dueño: todo con el teclado. Lo marcado «por revisar» se decidió sin él.

| Pedido | Qué quedó | Estado |
|---|---|---|
| La ventana | «/ventas» abre el panel de la derecha como el de la devolución (sus tarjetas): los tickets del día, el más nuevo primero, cada uno con su folio (como sale en el ticket), total, hora, quién cobró, caja, artículos, cómo se pagó y su estado («Cancelada», «Devuelta en parte», «Devuelta», «Ticket sin imprimir»); arriba el resumen del día. Componentes `VentasDelDia` y `EstadoDelTicket` | Hecho |
| Elegir qué día | ← → (con el folio vacío), los botones, «Hoy» (Alt+H) y la fecha (Alt+F; Enter regresa al folio). Un folio, con su letra o solo el número, se busca en cualquier día | Hecho |
| Por cajas | Abre en «Todas las cajas»; Alt+C pasa a cada caja y otra vez a todas | Hecho; abrir en todas y no en la de esa caja: por revisar |
| Con el permiso todo, si no los tuyos | Se reusa «Ver reportes de ventas» (al migrar, solo el dueño): con él, los de todos y el filtro de cajero (Alt+U); sin él, «Solo tus tickets», de cualquier día y de cualquier caja. Lo revisa el servicio (`VentasDeOtrosDias`: la lista, el folio y el detalle): pedir los de otro cajero es 403. Antes, sin el permiso se veían los de hoy de esa caja de todos los cajeros, y no otros días | Hecho; los suyos de otros días y cajas sin el permiso: por revisar |
| Abrir un ticket y actuar desde ahí | ↑ ↓ eligen, Enter (o el clic) lo abre: lo que lleva, total, redondeo, cómo se pagó (con qué pagó y el cambio), cliente, nota y cada devolución o cancelación (quién, cuándo, el motivo). Alt+I imprime el que no salió (sin motivo) o reimprime (con motivo); Alt+D abre la devolución con el folio, con sus reglas. ↑ ↓ en el detalle pasan al de arriba o al de abajo; Esc regresa a la lista y otro Esc cierra. Los botones de cada renglón se quitaron: todo va en el detalle | Hecho; las letras: por revisar |
| El folio de otro sin el permiso | No sale en la lista ni al buscarlo: dice que lo devuelvan escribiendo su folio en la venta (la devolución por folio no cambió) | Hecho; por revisar |
| Sin conexión | Como la devolución: las ventas están en la caja principal; sin ella lo dice y «Volver a intentar». En la sucursal 2 la PC es la caja principal | Sin cambio |
| Lo nuevo del servicio | `GET api/cajas/{caja}/ventas/{venta}?usuarioId=` (el detalle, `VentaDelDiaDetalleDto`, con el ticket como se reimprime); `VentasDeUnDiaDto.SoloLasSuyas` en lugar de `FolioSoloDeEstaCaja`. Sin cambios en la base | Hecho |
| Quedan sin permiso, de antes | `GET api/cajas/{caja}/ventas-del-dia` y `GET api/ventas/{venta}/ticket` (la caja ya no los usa para enseñar ventas) no revisan quién pide: con la llave de una caja dan los tickets de todos | Para después: revisar el permiso ahí también |

### 2026-11-26: imprimir el ticket de lo que cobra el celular

Pedido del dueño desde la app Android (rama `celular/imprimir-ticket`): el ticket de lo que cobra el celular sale en la impresora de
tickets; si no está en la red, la imprime la PC de la caja principal; en la caja se prende «imprimir automáticamente lo que cobra el
celular» y en el celular hay una casilla. Las rutas, el JSON y los errores: [el paso 11](celular-como-caja.md#11-imprimir-el-ticket-de-lo-que-cobra-el-celular-2026-11-26).
Lo marcado «por revisar» se decidió sin él.

| Pedido | Qué quedó | Estado |
|---|---|---|
| Por dónde sale | En la impresora de la caja en cuyo turno entró la venta. De red (`tcp://`): el servicio se la manda directo, sin la ventana de la caja. De Windows: la recoge la ventana de esa caja (cada 2 s, desde que abre) y la pone en su cola | Hecho; la caja del turno y no otra: por revisar |
| Dónde se configura | La impresora, donde siempre (caja.json): su ventana se lo dice al servicio. El interruptor «Imprimir lo que cobra el celular», en Configuración › Ticket, por sucursal, apagado al llegar; se maneja con el teclado | Hecho; por sucursal y apagado: por revisar |
| Lo que pide el celular | `imprimir` en el cobro (la respuesta dice `impreso`, `en-camino` o por qué no), `POST …/ventas/{id}/imprimir` para después (la primera vez sin motivo; si ya salió, reimpresión con su permiso y motivo) y `impresion` en `para-mandar` para la casilla | Hecho |
| «Sin imprimir» | La venta deja de estarlo cuando el papel sale (lo confirma la impresora de red o la ventana de la caja); si no, su primera impresión sigue sin pedir motivo, desde el celular o desde «Ventas del día» | Hecho |
| El cajón | No se abre con el ticket del celular | Decidido, por revisar |
| En la base | Una migración: `ConfiguracionesTicket.ImprimirLoDelCelular` y `Cajas.ImpresoraDeTickets` (ninguna va en la copia de las cajas) | Hecho |
| Sin probar | Con una impresora de verdad y con la impresora de Windows en la ventana de Windows: en la tienda, el fin de semana | Por probar |

### 2026-11-26: ajustes al modo servidor y selección de Oracle Cloud Always Free (PAYG)

Previo a decidir la activación del modo servidor, se ajustó el alcance de su primera fase y se eligió la nube gratuita:

- **Infraestructura decidida:** **Oracle Cloud Always Free en modo Pay-As-You-Go (PAYG)** (Querétaro, ARM64 `VM.Standard.A1.Flex`, $0/mes dentro de los límites gratuitos, exenta de recuperación por inactividad y con alerta de presupuesto en $1 USD; [central](servidor-remoto.md), [notas](notas.md#para-retomar-la-multisucursal)).
- **Videovigilancia:** queda **fuera del alcance del servidor** (sin puentes Raspberry Pi 5, clips ni vigilancia nocturna en el central; [cámaras](camaras.md)).
- **Bot de Telegram:** pasa a etapa de evaluación y comparativa ([evaluación](evaluacion-telegram.md)) sin decisión tomada todavía; sin importar lo que se decida después, **no entra en la primera fase del modo servidor**. La ausencia del dueño se gestionará con **permisos locales** (probablemente un encargado con suficiente poder de decisión).
- **WhatsApp e IoT:** ni la integración con WhatsApp ([whatsapp.md](whatsapp.md)) ni la integración IoT (contador de personas, detector de presencia y demás ideas IoT) entran en la primera fase del modo servidor.

### 2026-11-26: traspasos entre sucursales con un archivo (provisional)

Pedido del dueño: «una funcionalidad provisional hasta que exista el servidor. Traspaso de mercancía: en la sucursal que lo
tramita se puede armar una lista (escaneando o buscando de la db); después permite exportar un archivo; en la sucursal que
recibe se puede importar el archivo, si tiene el permiso se puede modificar a voluntad, si no lo tiene puede marcar cambios para
revisión». Va en el POS (no en el celular), en Inventario › Traspasos. Cómo se usa y la tabla completa de lo decidido:
[traspasos](traspasos.md). Lo marcado «por revisar» se decidió sin él.

| Pedido | Qué quedó | Estado |
|---|---|---|
| Armar la lista y exportar | «Nuevo traspaso»: cada escaneo suma uno (F10 busca por nombre), se guarda sola como borrador. Al exportar **sale la mercancía** y queda el archivo (`.traspaso.json`), con una clave de 8 letras para dictarla | Hecho; que salga al exportar: por revisar |
| Importar y recibir | Al importar no entra nada: se escribe lo que llegó y **entra al recibir**, al costo de la sucursal que recibe (el archivo no lleva costos) | Hecho; el momento y el costo: por revisar |
| «Si tiene el permiso» | Dos permisos nuevos: «Traspasos entre sucursales» (tramitar y recibir lo que dice el archivo; le llega a quien tiene «Agregar inventario») y «Traspasos: modificar lo que llegó» (recibirlo distinto; a quien tiene «Ajustar una existencia»). Sin el segundo, se deja «marcado para revisión» | Hecho; a quién le llegan: por revisar |
| Que no entre dos veces ni alterado | El mismo número en las dos bases (no se importa dos veces, ni donde salió) y una huella que no deja entrar un archivo dañado o cambiado a mano; contra quien sepa rehacerla, la clave que se dicta | Hecho; si hace falta más: por revisar |
| Productos entre dos bases | Por el código de la pieza, con los dos nombres a la vista; lo que no está queda «sin empatar» y lo empata quien puede modificar (no se dan de alta productos desde aquí) | Hecho; por revisar |
| En el piloto con eleventa | Solo el documento: no mueve existencias en el POS (la lectura de eleventa las regresaría), y lo dice. Al dejar eleventa, las mueve | **Por revisar** |
| En la base | Una migración: `Traspasos` y `TraspasosRenglones` (ninguna va en la copia de las cajas) y los dos permisos, que la migración de permisos reparte al arrancar | Hecho |
| Sin probar | La ventana de Windows («Guardar como» y «Abrir» con este archivo y una memoria), el lector de verdad y dos sucursales de verdad | Por probar |

### 2026-11-27: recibir mercancía con la factura (XML del CFDI)

Pedido del dueño: «revisa [la factura de ejemplo] para el modo de recibir mercancía; considera reutilizar la vista de traspaso de
mercancía si es posible; si no, crea una propia con características similares (el permiso y la funcionalidad)». Va en Inventario ›
Recibir con factura. Cómo se usa, qué entiende de la factura y la tabla de lo decidido: [recibir con factura](recibir-con-factura.md).
Lo marcado «por revisar» se decidió sin él.

| Pedido | Qué quedó | Estado |
|---|---|---|
| ¿La vista de traspasos? | Una propia con la misma forma (renglones «Dice / Llegó / Nota», «no venía», marcar para revisión): los traspasos por archivo se quitan al llegar el servidor, y una factura lleva costos y proveedor, que ya resolvían las compras. Por dentro es una compra (`Compra.ConFactura`) que se cierra con el mismo código | Hecho; por revisar |
| El permiso | Dos nuevos, «Puede» o «No»: «Recibir con la factura (XML)» (le llega a quien tiene «Agregar inventario») y «Recibir con factura: modificar lo que llegó» (a quien tiene «Compras: la nota y los costos») | Hecho; a quién le llegan: por revisar |
| Emparejar con el catálogo | Por la clave del proveedor ya emparejada antes, por el código de barras o por la clave guardada en el producto de ese proveedor; si no, a mano (escaneando o con F10), y se recuerda. «¿Es…?» si se parece | Hecho |
| El costo | El de la factura: importe − descuento + IVA e IEPS; el flete (servicio) no se toma; el precio de venta no cambia solo | Hecho; el flete: por revisar |
| No dos veces | Por el folio fiscal, al cargarla y al recibirla | Hecho |
| Solo con el teclado | El cursor en «Cargar», luego en el primer «Emparejar», de ahí al siguiente; Enter en «Llegó» al siguiente renglón; «Sí, recibir» con el cursor | Hecho (probado sin navegador) |
| En el piloto con eleventa | Solo el documento, como los traspasos: no mueve existencias; quedan el último costo y lo emparejado | **Por revisar** |
| Lo que no está en el catálogo (2026-11-28) | «Nuevo producto» o «Variante de…» abren la ficha de Productos ahí mismo, precargada con la factura (sin «¿Cuántas hay?»); al guardar se vuelve a la factura como estaba, con el renglón emparejado | Hecho |
| En la base | Una migración: en `Compras`, `ConFactura`, `MarcoId`, `MarcadoUtc`, `MovioExistencias`; en `ComprasRenglones`, `Llego`, `Nota`, `Agregado`, `PresentacionReconocidaId`. Nada va en la copia de las cajas | Hecho |
| Sin probar | La ventana de Windows («Abrir» con un `.xml`), el lector de verdad y una factura real contra el catálogo de la tienda | Por probar |

### 2026-11-27: el conteo del celular en el piloto, con la lista por capturar en eleventa

La «entrega 1» de [el conteo con el celular, reportado a eleventa](propuestas/conteo-del-celular-a-eleventa.md). Lo marcado «por
revisar» se decidió sin el dueño. El detalle y el contrato del celular: [celular-como-caja](celular-como-caja.md#en-el-piloto-con-eleventa-la-lista-por-capturar-2026-11-27).

| Qué | Qué quedó | Estado |
|---|---|---|
| Recibir el conteo en el piloto | `para-contar` y `mandar-conteo` contestan como fuera del piloto (`piloto-eleventa` ya no sale) e Inventario (F4) ofrece «Conteos del celular» | Hecho |
| Comparar contra eleventa | Al abrir y al aceptar se pide la lectura de eleventa y se espera (hasta 10 s); sin ella no se acepta. Los ajustes de la lectura cuentan como movido desde que se contó, ya no como «otro conteo» | Hecho; los 10 s: por revisar |
| Aceptar | No cambia existencias ni le escribe a eleventa: cada producto con diferencia queda «por capturar en eleventa». La lista se imprime, se saca a Excel y se cierra con «Ya lo capturé en eleventa» (pregunta antes de cerrar) | Hecho; que pregunte: por revisar |
| Dos listas con el mismo producto | Gana la que se contó al final: la diferencia sin capturar de la más vieja ya no se captura | Hecho; por revisar |
| Para la app | Acepta `enviadoUtc` (corrige el reloj del celular) y `contadoUtc` por renglón; cada renglón de la respuesta trae `eleventa` (`por-capturar`, `capturado`) | Hecho; `capturado` no venía en el encargo: por revisar |
| En la base | Una migración: `Eleventa` y `ContadoUtc` en los renglones del conteo, `CapturoId` y `CapturadoUtc` en la lista | Hecho |
| Límite conocido | Lo que eleventa vendió en los minutos antes de contar y la lectura no traía se tomaba como vendido después. Resuelto el mismo día: lo movido desde que se contó sale del kardex de eleventa (abajo) | Hecho |
| Sin probar | En una ventana de Windows con eleventa de verdad, la impresora y un celular con la app | Por probar |

### 2026-11-27: el conteo del celular, mandado a eleventa

La «entrega 3» de [el conteo con el celular, reportado a eleventa](propuestas/conteo-del-celular-a-eleventa.md): con un interruptor
apagado de fábrica, aceptar el conteo le escribe a eleventa cada diferencia como un ajuste de inventario. Lo marcado «por revisar»
se decidió sin el dueño. El detalle: [migracion-eleventa](migracion-eleventa.md#el-conteo-del-celular-mandado-a-eleventa-entrega-3)
y [celular-como-caja](celular-como-caja.md#con-mandar-los-conteos-a-eleventa-el-ajuste-va-solo-2026-11-27).

| Qué | Qué quedó | Estado |
|---|---|---|
| El interruptor | «Mandar los conteos a eleventa», en Configuración › Inventario (solo en el piloto), con «Configuración de la tienda», con el teclado. Apagado de fábrica; hace falta además el puente escribiendo. Apagado, todo sigue como la lista por capturar | Hecho; dónde quedó: por revisar |
| Aceptar | Cada producto con diferencia cambia la existencia de aquí y entra a la bandeja hacia eleventa con su marca (su hora, fijada una vez); el puente lo escribe como ajuste, uno por transacción | Hecho |
| Cómo va cada producto | «Va a eleventa», «Ya quedó en eleventa (ajuste #folio)» o «Eleventa no lo tomó: …», en la caja («Mandados a eleventa», con «Actualizar») y en el celular (`pendiente`, `enviado`, `por-revisar`) | Hecho |
| Lo que eleventa no toma | Queda por revisar con su motivo, su existencia de aquí regresa y lo demás sigue. Eleventa restaurada o apagada: como las ventas | Hecho |
| La lectura | Cuenta el ajuste pendiente como una venta pendiente: la existencia no rebota, y el ajuste del POS no vuelve como movimiento | Hecho |
| Lo movido desde que se contó | Del kardex de eleventa, por la hora de cada movimiento; lo ajustado a mano allá después de contar no se manda | Hecho; depende de que los relojes de las PC coincidan: por revisar |
| En la base | Una migración: el interruptor, el renglón del conteo en la bandeja, y la marca, el folio del ajuste y el motivo en cada renglón | Hecho |
| Probado | La suite con el Firebird de prueba, de punta a punta; y contra una copia de una base real en la PC de desarrollo (20 productos, todo en ✓ con `observar-eleventa`) | Hecho |
| Sin probar | En la tienda, contra la copia de ensayo y con el eleventa abierto (entrega 4); la red caída a media bandeja con ajustes | Por probar |

### 2026-11-28: juntar imágenes para Word

El dueño pidió una herramienta **dentro del POS** (nada de scripts sueltos) para el trabajo de recibir decenas de imágenes
por WhatsApp y acomodarlas en Word. [Propuesta](propuestas/juntar-imagenes.md), [interfaz](propuestas/juntar-imagenes-interfaz.md)
y [maqueta](propuestas/juntar-imagenes-maqueta.html). En corto: `Ctrl+Alt+J` en cualquier programa empieza a juntar, cada
imagen que se copie en la app de WhatsApp entra sola, `Ctrl+Alt+J` otra vez abre una ventanita con el tamaño (alto, ancho
o «en N hojas») y `Enter` deja todas en el portapapeles para pegarlas en Word ya con su tamaño.

Decidido por el dueño: el flujo con Word (no imprimir desde el POS, que queda para después); las imágenes van **tal como
llegaron**, sin achicar ni recomprimir; el contador arriba a la derecha, sin sonido; la ventanita se cierra sola al
copiar; en las cajas se usa la app oficial de WhatsApp para Windows. Siguen abiertas las preguntas del final de la
propuesta (el alto más común, el Word de cada PC, los márgenes, las líneas de corte, el atajo).

### 2026-11-28: quitar el fondo de fotos y panel de herramientas

Segundo módulo de imágenes, pedido por el dueño: quitar el fondo de fotos de personas (casi siempre selfies que llegan
por WhatsApp) para documentos, con el mismo flujo de copiar en WhatsApp y pegar en Word.
[Propuesta](propuestas/quitar-fondo.md), [interfaz](propuestas/quitar-fondo-interfaz.md) y
[maqueta](propuestas/quitar-fondo-maqueta.html). Todo corre en la caja, sin internet, con el modelo MODNet (Apache 2.0,
26 MB) en ONNX Runtime; RMBG de BRIA se descartó por su licencia no comercial.

Decidido por el dueño: **un solo atajo** (`Ctrl+Alt+H`) abre un **panel de herramientas** con una letra visible por
herramienta (J juntar, F quitar fondo, y las que vengan), porque aprenderse un atajo por herramienta no es posible.
Reemplaza al `Ctrl+Alt+J` de juntar. Siguen abiertas: el atajo, las medidas para documentos y el tono de azul.

### 2026-11-30: el costo del producto de un papel, precargado

El dueño: al elegir el producto de un papel en la Configuración, que se precargue su información de costos (antes solo se tomaba su precio
de venta para el margen). Ahora su costo promedio en la sucursal, o su último costo de compra, llena el precio del paquete, y su precio de
venta da el margen. [Cómo](impresion.md#el-papel-por-omisión-y-el-de-cada-impresión-2026-11-29).

### 2026-11-29: el papel por omisión y el de cada impresión

El dueño pidió elegir el papel correcto de cada impresión en F2 (P en la tarjeta: se vuelve a calcular su precio) y un papel por omisión en
la Configuración, con el que se cobra lo que no dice su papel o trae uno que no está en la lista. También, que «Elegir» el producto de un
papel ponga el cursor en el cuadro para buscar, y que el doble clic en una tarjeta de F2 la agregue al ticket. [Cómo](impresion.md#el-papel-por-omisión-y-el-de-cada-impresión-2026-11-29). **Por
revisar** (decidido sin él): que una tarjeta del contador que se encoge con lo que llega tarde vuelva a carta normal.

### 2026-11-28: las copias del panel, contadas por la impresora

El dueño: «solo la detección de copias, para poder agregarlas al ticket similar a una impresión». La WF-6590 cuenta aparte las caras
copiadas (su tabla por función, medida en la tienda el 2026-11-28): el POS las lee con el contador y lo que nadie registró sale en F2 como
«Copias del panel», en la línea «Copias»; lo impreso sin registrar queda en «Celular o sin registrar». Si salieron del alimentador trasero
(donde cambia el papel todo el día) piden revisar el papel. Con Control Print también salen. **Por revisar:** que salgan con Control Print
en la caja 2 (las copias que se cobran a mano en eleventa en la caja principal también saldrían ahí por cobrar) y los grupos seguidos de la
hora pico, que se miden un fin de semana. [Cómo](impresion.md#celular-y-copias-sin-registrar-las-tarjetas-copias-o-celular).

### 2026-11-29: minimizar la ventanita de juntar

Pedido del dueño: minimizar fácil la ventanita de juntar imágenes para seguir en el POS u otro programa sin perder lo que lleva.
`Alt+M` o el botón «Minimizar» (o el de la ventana) la dejan tal como está: orden, giros, sin fondo, tamaño y hoja. Mientras está
minimizada, el contador dice cuántas esperan; un clic en él, o `Ctrl+Alt+H` y V, la regresa. Minimizada no se borra a los 15 minutos.

### 2026-11-29: herramienta «Capturas» (entregas 1 y 2 de la propuesta)

El dueño pidió empezar ya, sin esperar la prueba del sábado; [la propuesta](propuestas/recorte-de-capturas.md) va en el PR #252.
- **C en el panel:** «Capturas de pantalla». Si lo copiado parece captura, sale elegida, la miniatura enseña el recorte punteado y esa
  captura entra como la primera.
- **Es juntar con el recorte puesto:** cada captura se recorta al llegar, con `CapturasDePantalla` en Nucleo, el mismo algoritmo y umbrales
  que el prototipo, sobre una copia de 1200 px.
- **La ventanita:** ✂ en las recortadas, `X` quita o pone el recorte, y `Espacio` la enseña completa con el recorte punteado.
- **Sus ajustes van aparte:** de fábrica, Por hoja con 3.
- **En Word:** va la imagen completa con `\piccrop*`; se corrige con Recortar o Restablecer imagen.
- **Juntar imágenes no recorta.**

**Falta probarlo en la tienda:** que el Word de la caja respete `\piccrop` (`propuestas/recorte-de-capturas/prueba-en-word.rtf`) y capturas
reales.

### 2026-11-29: juntar imágenes, hoja completa, por hoja y márgenes con nombre

Pedido del dueño. Son dos funciones distintas:
- **En hojas** reparte todas las imágenes en N hojas. Ahora tiene la casilla **Hoja completa** (`Alt+C`): se reparten parejas
  (7 en 3 hojas son 3, 2 y 2) y cada una ocupa lo más que deja su lugar.
- **Por hoja** (`Alt+P`), la pestaña nueva, pone N imágenes en cada hoja; 1 es la hoja completa.

En las dos, la cuadrícula es la que deja más área, igual en todas las hojas. Con **Girar** (`Alt+G`, prendida de fábrica), la que sale más
grande girada se gira, por ejemplo una foto acostada en una hoja vertical. En Word, cada hoja empieza con salto de página.

**Márgenes con nombre:** se eligen de una lista junto a la hoja. Los de fábrica son Normal (2.5 y 3 cm, como Word) y Estrecho (1.27 cm).
En «Cambiar» se guardan los de ahora con un nombre (Enter) o se borran; se recuerdan en la caja de una vez, aunque no se copie.

### 2026-11-29: cotizar con el cuadro del driver de Epson (estudio)

El dueño pidió estudiar si Cotizar puede usar las Preferencias de impresión del propio driver de Epson (póster en 4 o 9 hojas, varias páginas
por hoja; quien imprime ya lo conoce). Sí, en la caja de Windows (`DocumentProperties`, sin imprimir): lo común ya se sabe leer; el póster
va en la parte privada de Epson y hay que medirlo en la tienda, lo que también arreglaría cobrar lo impreso en póster.
[Propuesta](propuestas/cotizar-con-el-driver.md). **Hecho el mismo día** (el dueño): en Cotizar, «Opciones del driver…» y el papel de la lista
de la Configuración (como en F2); `diagnosticar-driver` para medir el póster en la tienda. **2026-11-30:** medido en la tienda; el póster
se lee de la parte privada de la WF-6590 y se cotiza y se cobra al imprimir, cada página en sus hojas
([el póster, medido](propuestas/cotizar-con-el-driver.md#el-póster-medido-2026-11-30)).

### 2026-11-28: el «!» de los avisos y las hojas en la charola

El primer encargo de esta vuelta del módulo de impresión: un «!» arriba de la caja con los avisos de cada módulo (un registro genérico,
porque Telegram está en pausa) y su primer aviso, las hojas que se acaban. Lo encontrado y cómo quedó: [las hojas en la
charola](impresion.md#las-hojas-en-la-charola) y [los avisos de arriba](impresion.md#los-avisos-de-arriba-de-la-caja). Lo marcado «por
revisar» se decidió sin el dueño.

| Qué | Qué quedó | Estado |
|---|---|---|
| El registro de avisos | Del POS (`IAvisos`, `RegistroAvisos`, la tabla `Avisos`): cada módulo pone y quita los suyos por clave, con de quién es, el nivel, el texto, desde cuándo y su acción. No viaja a la copia de las cajas | Hecho |
| El «!» | Entre «Configuración» y el punto verde. Atenuado y sin cuenta sin nada que atender; ámbar con cuenta; rojo con algo urgente. Encima, clic o **Alt+A**; ↑ ↓ Inicio Fin, Enter, Esc y Tab | Hecho; el atajo (Alt+A) y cómo se ve sin avisos: por revisar |
| ¿La impresora dice cuántas hojas le quedan? | No, por lo que se sabe: Control Print nunca lo leyó (2,581 lecturas sin nada del papel) y las Epson de inyección solo saben si hay. Se lee igual (Printer-MIB y el «sin papel» del ST2) y se usa si lo dice | Por verificar en la tienda, con las acciones «sin papel» del antes y después |
| El cálculo | Se anota cada llenado desde el «!» (hojas o «La llené», charola y tamaño); se restan las hojas de lo que sale de esa charola; se avisa con lo que se imprime a esas horas: las próximas 2 h, o hasta el final de la hora pico si empieza en menos de 3 h; urgente si no alcanza para media hora o dice «sin papel» | Hecho; los umbrales: por revisar |
| Las charolas | WF-6590: charola de 500 y alimentador trasero de 80 (de inicio, con oficio); L5590: bandeja de 100. A cada charola van los trabajos del tamaño de su último llenado | Hecho; las opcionales de 500 no están: por revisar si la tienda las tiene |
| En la base | Una migración (`AvisosYPapel`): `Avisos` y `LlenadosPapel` | Hecho |
| «Cotizar» en F2 | El dueño (2026-11-28) no lo encontraba (solo estaba en Ctrl+Q y en «/»): un botón «Cotizar» arriba de F2, que abre el mismo selector del PDF; se llega con Tab | Hecho |
| «Agrandar» con el motivo abierto | Con la × de una tarjeta abierta (el motivo de «No vendida»), «Agrandar» agrandaba el motivo: ahora regresa a la lista y agranda la lista (también con las copias o una tarjeta del contador abiertas, y al reducir). El motivo se deja sin marcar | Hecho |
| La calibración a mano | El dueño (2026-11-28: «solo a mano», sin archivo): en Configuración › Impresoras e impresiones, «Escribir a mano» en la calibración de cada impresora: la corrección del negro, cian, magenta y amarillo (de 0.2 a 6, como la calibración confiable) y las caras por caja de mantenimiento. Enter de campo en campo y guarda en el último, Esc cancela; solo con «Configurar la impresora», a la bitácora. Con Control Print, la 1 se sigue calibrando allá. Para la WF-6590 que leía Control Print, lo que midió (datos del 2026-11-20): negro 0.529, cian 3.995, magenta 3.108, amarillo 1.684, caja 35,878 caras | Hecho; escribirla en la tienda: del dueño |
| Sin probar | En Windows y en la tienda: la ventana de la caja con Alt+A, el selector del PDF desde «Cotizar», y lo que dicen de verdad las tres impresoras sin papel | Por probar |

### 2026-11-28: el turno propio del POS en eleventa

Lo que se vio en la tienda con la base real: eleventa escribe los acumulados de su turno desde su memoria, así que cada venta suya
borra del corte lo que el POS sumó en el mismo turno. Decisión del dueño: el POS escribe en su propia caja de eleventa, en un turno
que abre y cierra el puente, y su corte se hace en el POS. Con `Eleventa:TurnoPropio`, apagado por omisión. El detalle:
[migracion-eleventa](migracion-eleventa.md#el-turno-propio-2026-11-28); cómo prenderlo: [guía](pruebas-en-tienda.md#el-turno-propio-del-pos-en-eleventa).
Lo marcado «por revisar» se decidió sin el dueño.

| Qué | Qué quedó | Estado |
|---|---|---|
| La opción | `Eleventa:TurnoPropio`. Apagada, todo como antes (el turno compartido y el corte en eleventa) | Hecho |
| Una caja y un turno para todo el POS | Todas las cajas del servicio escriben como `Eleventa:Caja`, en el turno del puente; `Eleventa:Cajas` no se usa (se avisa). El fondo del turno de eleventa es el del turno del POS que lo abre | Hecho; el fondo de las demás cajas no va a eleventa: por revisar |
| La guarda | Solo se escribe en el turno que abrió el puente (anotado en la base del POS: su hora antes de abrirlo, su número después). Con un turno ajeno abierto en esa caja, o en una caja a la que eleventa entró en los últimos 7 días, no se escribe y lo cobrado espera | Hecho; los 7 días: por revisar |
| Eleventa abierto en la caja del POS | Cada entrada a eleventa cambia `CAJAS.ULTIMO_INGRESO` aunque el turno siga abierto (visto en la matriz el 2026-11-28, caja 2). Con el turno del puente abierto, si esa hora ya no es la que dejó el puente al abrirlo, no se escribe ni se cierra nada y lo cobrado espera («…alguien entró a eleventa ahí…») | Hecho; no se levanta solo: se cierra eleventa ahí y se cambia de caja o se apaga `TurnoPropio`. Por revisar |
| El corte | El corte Z de cada caja, aquí. Anota en eleventa lo que faltó o sobró y cierra el turno de eleventa cuando ya no queda ningún turno del POS abierto ni nada por mandar. Aviso en el chip si lleva más de 36 horas abierto | Hecho; las 36 horas: por revisar |
| El celular | No tiene turno en el servicio (lo que cobra entra en el de una caja): no retiene el turno de eleventa, y después del corte el servicio le contesta 409 `sin-turno`, como siempre. No se programó «cerrar el turno del celular desde el POS»: no hay turno que cerrar | Por revisar con el dueño (él habla de un turno del celular) |
| La caja | Separa «solo efectivo» (sigue) de «el corte se hace en eleventa» (ya no): corte, aviso de retiro y cancelar en el mismo turno, como siempre; también sin conexión. Una caja de antes sigue sin ofrecer el corte | Hecho |
| Devolver y cancelar | Aquí, solo lo del turno de eleventa que sigue abierto (el del puente); lo anterior, en eleventa. El corte del día se cierra aquí | Decidido por lo más seguro; por revisar |
| El turno viejo de la caja elegida | `cerrar-turno-eleventa` en las herramientas: lo enseña, pide escribir «CERRAR n» y lo cierra; se niega si a esa caja entraron hoy | Hecho |
| El cambio de un modo al otro | Sin turno abierto en el POS y sin pendientes. Un turno del POS que venía del modo compartido sigue con su adopción anotada y ese día se ve como «del piloto» en el corte del día | Por revisar |
| En la base | Una migración: la tabla `TurnosPropiosDeEleventa` | Hecho |
| Sin probar | En la tienda, contra la base real y con eleventa abierto en la caja 1; qué enseña eleventa de un turno abierto por el puente en una caja sin PC | Por probar |

### 2026-11-28: marcar impresiones como servicio

El dueño pidió reconocer la CURP, el acta y el recibo y **sugerir** marcarlas como servicio (nunca en automático), y un botón para
marcar cualquier impresión como servicio con lo que se cobró. Antes, una propuesta de cómo manejar los servicios:
[servicios en las impresiones](propuestas/servicios-en-las-impresiones.md). Con los datos de Control Print, por el nombre se reconocen
562 de 3,438 trabajos (404 CURP en 55 días, contra 133 vendidas con su producto en el año: se cobran como impresiones). Hecho, sin
cambiar el cobro: el reconocedor y la sugerencia en F2 («¿CURP?»). **Por decidir con el dueño:** las 7 decisiones de la propuesta (la
recomendada: la impresión con su servicio, sin producto «Servicio» en el ticket). Descartado por ahora: el temporizador (el dueño). Pospuesto:
borrar la miniatura de lo reconocido, para una sección propia de los datos de los clientes.

**Corregido por el dueño (2026-12-02, #310):** «todo como ahora» incluía que los **servicios registrados** (CURP, recibo y acta,
los que tienen producto) se siguieran cobrando con su producto: marcados en F2, van en su propia línea, con su producto, como antes
en eleventa ([los servicios registrados](propuestas/servicios-en-las-impresiones.md#los-servicios-registrados-con-su-producto-2026-12-02);
`ServiciosConSuProducto.cs`). Lo que sigue en este párrafo vale para los demás servicios, que siguen en «Impresiones».

**Decidido por el dueño (2026-11-28): todo como ahora y medir.** El ticket, los cortes, el inventario y eleventa siguen diciendo
«Impresiones»; se agrega marcar una impresión como servicio en F2 (S, con lo que se cobró y una nota) y el concentrado: el Excel de
Impresiones por período trae los servicios marcados, por tipo, y lo que se reconoce por el nombre, también del historial de Control Print
(`importar-historial-control-print`). En unos meses se analiza si conviene un producto o un servicio y cómo descontar los consumibles. Lo
que se decidió sin él (lo cobrado es el total, se puede cobrar menos, la tecla S, varias en un servicio), por revisar, en la
[propuesta](propuestas/servicios-en-las-impresiones.md#lo-que-se-decidió).

### 2026-11-28: las impresiones por cobrar en el celular

Encargo de la app Android (0.5.6, el botón «↖ Impresiones», apagado): el celular lee lo que falta cobrar (sin costos) y lo lleva al cotizar,
cobrar y mandar ([paso 13](celular-como-caja.md#13-las-impresiones-por-cobrar-en-el-celular-2026-11-28)).

| Qué | Qué quedó | Estado |
|---|---|---|
| Leer | `GET /api/cajas/{id}/impresiones` (las de F2, sin costos, con firma y 204), `…/cuantas`, las miniaturas y `…/estado` | Hecho |
| Llevarlas | `impresiones` e `impresionesControlPrint` en cotizar, cobrar y mandar; su línea sin redondear; 409 `impresiones` y `control-print` | Hecho |
| La que lleva un ticket del celular | El dueño: **solo se marca** (gris y «En el ticket de Celular de …» en F2) y se elige igual; la app avisa lo que ya se cobró (`…/estado`). La marca vive en memoria, 2 h | Hecho; lo que dura la marca: por revisar |
| El cobro doble | El dueño: «sí, ahora». La impresión se marca cobrada dentro del candado del cobro, solo si sigue por cobrar (caja y celular) | Hecho |
| «No vendida» y «Cobrar lo que salió» desde el celular | El dueño: no, solo en la caja | Decidido |
| Sin probar | En Windows y con la app de verdad (su prueba contra el servicio, como `ContarContraElPosTest`) | Por probar |

### 2026-12-03: la corrección de la auditoría 2, ola 1

El [informe de la auditoría 2](auditorias/auditoria-2-informe.md) se corrige por olas. La ola 1 es lo que frena el próximo
instalador y no espera respuestas del dueño: el cobro del celular una sola vez, enlazar el central con PIN, la base y sus
respaldos, actualizar sin quedar a medias y estos documentos. Lo nuevo que se decidió sin él va aquí, con la recomendación del
informe, **por revisar**. Lo que cambiaría algo que el dueño ya decidió no se aplica solo: espera su respuesta (sección 5 del
informe). El dueño contestó el 2026-12-03: [la sección que sigue](#2026-12-03-lo-que-decidió-el-dueño-sobre-la-auditoría-2).

| Qué | Qué quedó | Estado |
|---|---|---|
| **Enlazar la sucursal con un central** (AD-01 y AD-02; parte de la decisión D1 del informe) | Enlazar con el central pide **el PIN de quien enlaza**, como restaurar un respaldo: es lo que de verdad protege, porque hoy basta la llave de una caja. Solo desde la ventana de la caja principal, en la PC del servicio: no desde otra caja, el celular ni el navegador. Con `http://`, solo una dirección de NetBird (100.64.0.0/10) o la misma máquina. ~~`https://` se rechaza hasta que el dueño lo decida~~ **Lo decidió el dueño el 2026-12-03** («https me parece bien»): `https://` se acepta, a cualquier dirección, solo con la validación normal del certificado. Enlazar o desenlazar deja un aviso en el «!» de todas las cajas. `Central:Activo` (en `servicio.json`) viene apagado de fábrica: sin él no está la tarjeta «Central», no se puede enlazar y no se sube nada. AD-01 es nuevo (entró con el #304) y ninguna decisión del dueño lo cubría | ~~Decidido, por revisar (2026-12-03)~~ **El PIN de quien enlaza y `https://`: decididos por el dueño (2026-12-03)**, con D1 («la recomendada») y «https me parece bien». **Decidido, por revisar (2026-12-03):** solo desde la ventana de la caja principal, `http://` solo en NetBird o la misma máquina, y `Central:Activo` apagado de fábrica. En `main` con el #324 |
| **Actualizar sin quedar a medias** (A12-03, A12-01) | Un corte a media actualización ya no deja el servicio deshabilitado: `actualizar.ps1` deja la nota `actualizando.txt` y, al correr otra vez el mismo instalador o paquete, termina o regresa sola con el respaldo de esa vez: los programas, y la base solo si la versión nueva la dejó a medio migrar o no llegó a empezar a migrarla; si pudo vender con la base que hay, no la regresa (sigue hacia adelante con un paquete más nuevo, o dice NO VENDAS) ([instalación](instalacion.md#si-algo-sale-mal)). Configuración › Actualización solo toma instaladores de este repositorio armados a mano o por una etiqueta `prueba-*`, y en la tienda solo de `main`; el de un PR se llama `PR-PapeleriaPos-Instalador-1.0.<número>`. Lo que siguió, antes de encender el central (D10): la nota no se pierde aunque el corte caiga al cambiarla, y al seguir hacia adelante se queda hasta el respaldo nuevo; con la misma versión, el servicio detenido se arranca, y si no contesta el instalador aplica lo contestado y dice NO VENDAS sin tocar el programa ni la base; sin la base en su lugar, NO VENDAS y dónde están las guardadas, sin `-Forzar` | En `main` con el #323, y después el #342, el #345, el #347 y el #348 ([instalación](instalacion.md#si-algo-sale-mal)) |
| **La migración con su respaldo** (A12-02 y A12-05) | Antes de migrar, el servicio respalda la base («Antes de actualizar»); si la migración se corta o falla, el siguiente arranque pone ese respaldo y migra otra vez. Si se rinde, no arranca y dice cómo regresar: volver a correr el mismo instalador; si el instalador dice que ya está instalada (se borró la nota de la actualización), avisar a soporte: la base ya es la de antes. Una base que migró una versión más nueva no arranca y el registro dice qué respaldo conoce ([instalación](instalacion.md#los-respaldos-de-la-base)). **Decidido, por revisar:** se rinde con 2 fallas de la migración misma por versión (los cortes y los errores pasajeros no cuentan como fallas), o con un techo de 20 intentos, que sí los cuenta, para que algo que tumba al proceso cada vez no se quede regresando el respaldo para siempre; al llegar, se queda en estado seguro, con la base como antes de migrar. Con el disco lleno no se gasta intento: se reintenta cada minuto, sin límite, como antes, y el registro dice que se libere espacio. El techo es para siempre con esa versión (unos 18 minutos con la recuperación de Windows), y nadie recibe aviso: lo dicen el registro y el Visor de eventos. Un tope de 3 respaldos de antes de migrar al día mientras ninguna migración termina: después, el servicio no arranca hasta el día siguiente o hasta volver a correr el instalador, con la base como antes de migrar. Un error de lectura o escritura con menos de 64 MB libres cuenta como disco lleno | En `main` con el #326 (y el #344 y el #346: un aviso que no se puede escribir en el Visor de eventos ya no hace fallar la migración) |
| **Los respaldos fuera del disco y con tope** (A12-04 y A12-09 a) | Una segunda carpeta (`Respaldos:SegundaCarpeta`) que recibe cada respaldo en cuanto sale, en la subcarpeta de su sucursal (anotada en `respaldos-subcarpeta.txt`, junto a la base), y se lee de vuelta para compararla (no prueba que una USB guardó bien cada parte); nunca se crea sola. Un tope de espacio por carpeta; cuando se lleva un día entero, Configuración › Respaldos dice desde cuándo hay. Fuera de la tienda todavía no sale nada ([instalación](instalacion.md#los-respaldos-de-la-base)). **Decidido, por revisar:** el tope, 5 GB por carpeta, con 7 días de todas las copias y después una por día; bajo el tope, primero se van las de más de una por día y después los días más viejos (con 5 respaldos al día y la base de hoy o la de un año, unos 112 MB, se guardan los 30 días; con unos 190 MB, unos 22). La copia a la segunda carpeta, justo después de cada respaldo, con un límite de 30 minutos; cada hora se reintenta. La subcarpeta lleva el nombre de la sucursal y el principio de su Id | En `main` con el #329 |
| **Un ticket del celular se cobra una sola vez** (A5-01, A5-02 y A5-03) | El ticket lleva su Id, guardado con él en el celular; cambia solo cuando se cobra o se vacía. Después de un cobro sin respuesta, «Cobrar» primero le pregunta al POS por ese Id ([la pregunta](celular-como-caja.md#ya-se-cobró-get-apicajasidcobrarticketid)): si ya se cobró, lo enseña cobrado y no lo cobra otra vez. Si no se sabe (sin red, o un POS sin esa pregunta), se queda «en duda» con el mismo Id y se puede cobrar igual, nunca dos veces. Lo que se escanea mientras se cobra, se manda o se manda el conteo se queda en la lista. No hace falta decisión del dueño: cabe en «sin bloquear la venta» (regla R-A1 del [informe](auditorias/auditoria-2-informe.md)) | En `main` con el #325 (el POS; el dueño lo aprobó el 2026-12-03, «Sí, al pasar») y el #337 (la venta dice si la cancelaron en una caja); en la app, la 0.5.10 y la 0.5.11 (Marioalr/papeleria-pos-android#44, sin publicar), que lo cierra también al volver a abrir la app |

### 2026-12-03: lo que decidió el dueño sobre la auditoría 2

El dueño contestó las decisiones del [informe](auditorias/auditoria-2-informe.md#5-decisiones-que-le-tocan-al-dueño) y de su
compuerta el 2026-12-03, en la sesión de revisión. Todo es **decidido por el dueño (2026-12-03)**, no «por revisar»; entre
comillas, sus palabras. Salvo lo que dice otra cosa, está por hacer: va en las olas de la corrección.

| Decisión | Lo que dijo el dueño | Lo que queda |
|---|---|---|
| **D1. Las llaves de caja** (A6-10, AD-01) | «la recomendada» | Hecho: lo mínimo en #324/#355 (PIN para usuarios, equipo y central; freno por cuenta; copia del celular sin hashes) y sesión completa con vencimiento atada a la caja en #365/#369 (`2G`) y app `v0.5.13` ([revisión](auditorias/auditoria-2-revision.md)) |
| **D2. HTTP en la red de la tienda** (A6-12) | «ningún cliente se conecta a la red, si necesita internet se comparte con el celular como módem, PERO los empleados sí se conectan y considero un riesgo grave confiar solo en que nadie mal intencionado se conectará» | Hecho en código (#365/#369 `2G` y app `v0.5.13` #47): TLS con certificado propio fijado y transición cerrada. Falta actualizar PCs reales y validar Wi-Fi en tienda |
| **D3. Lo que sube «sin conexión» de una caja que sí estaba en línea** (A9-01, A9-02) | «lo recomendado» | Entra «por revisar» y se ve en el corte del día, porque ya se cobró |
| **D4. Devolver lo pagado por transferencia** (A9-51, A9-51b, A13-01) | «lo recomendado» | Rechazada: nunca en efectivo. Sin verificar: con la autorización de quien verifica transferencias. Si llegó: por el mismo medio. Reemplaza el «en efectivo» del 2026-10-03 ([control](fase-1-control.md#decisiones-de-la-revisión)). Lo recomendado incluye además, y también lo aceptó: el tope del cajero cuenta lo ya devuelto del mismo ticket, y las transferencias sin verificar avisan a los 2 días y nunca desaparecen de la lista |
| **D5. «S» debajo del costo** (A8-02) | «recomendado» | El mismo piso «nunca debajo del costo» que Ctrl+E, con su renglón en la bitácora, sin pedir ningún permiso nuevo. Reemplaza el punto 8 del 2026-11-29 ([cambiar el precio de una impresión](propuestas/cambiar-precio-de-una-impresion.md)) |
| **D6. «Para revisar hoy»** (A9-50) | «lo recomendado» | Un bloque en el corte del día, por cajero (eliminados, descuentos, devoluciones, mermas, conteos, impresiones no vendidas y lo que llegó después del corte), y esos avisos en el «!» de la caja, no en Telegram |
| **D7. La principal sin conexión** (A3-53) | «sí, lo recomendado» | La principal lleva una letra solo para lo que cobra sin conexión. En línea sigue sin letra ([los folios](#2026-11-22-los-folios-sin-letra)) |
| **D8. La segunda copia del respaldo** (A12-04, A12-06) | «va a la nube, solo hay que revisar si tiene que ser manual o se puede automatizar (tenemos gdrive)» | La segunda copia va a Google Drive, que ya tienen. Si se hace a mano o se puede automatizar se investiga en la ola 2, con el cifrado antes de que salga de la tienda. La carpeta para esa copia (`Respaldos:SegundaCarpeta`) llegó con el #329 |
| **D9. La base dañada tras un apagón** | «lo recomendado» | Se sigue vendiendo, con un respaldo «de rescate» cada hora y una herramienta para rescatar lo vendido después |
| **D10. Las actualizaciones** (A12-08) | «lo recomendado» y una regla (abajo) | El token de GitHub de la caja, de solo lectura; «Actualización», solo para quien tiene «Configuración de la tienda». **Regla:** «antes de prender el central las actualizaciones llevarán una revisión sumamente exhaustiva y todos los riesgos o huecos deben estar resueltos antes de considerar el piloto terminado» (también en [decisiones vigentes](#decisiones-vigentes)). **Cómo se lee, para el central** (dueño, 2026-12-03: «al central le basta»): el central necesita cerrado lo de seguridad, dinero y actualizaciones, y no espera al resto de la ola 3; eso es para dar el piloto por terminado. La revisión de las actualizaciones tiene dos ejes, «la protección y persistencia de los datos y la supervivencia ante la ausencia física de personal cualificado», y se hace antes de encender el central, no ahora |
| **D11. La sucursal 2 en eleventa** | De sus impresiones: «que alguien novato pueda saber cuánto cobrar sin intervención» (lo demás, sin una frase para citar) | El POS instalado ahí va dos o tres versiones atrás, nunca escribió en la base y todo se lleva en eleventa. Para el dueño, **el módulo de impresiones es urgente y prioritario**, para que un cajero nuevo sepa qué cobrar, y **el central se vuelve necesario** para ver los registros a distancia. **Sus impresiones:** la meta es «que alguien novato pueda saber cuánto cobrar sin intervención»; sin una salida «Se cobró en eleventa» en F2 (confirma lo del 2026-11-08); por ahora los mismos precios que la matriz, que se ajustan en la Configuración; todavía sin fecha para poner ahí la 1.0.157. **El orden lo decidió el dueño el 2026-12-04:** con sus palabras, en [decisiones vigentes](#decisiones-vigentes) («El orden: el central, la sucursal 2 y la matriz») |
| **D12. Qué agregar al puente** ([sección 8.3](auditorias/auditoria-2-informe.md#83-lo-que-conviene-agregar-al-puente-si-la-convivencia-se-alarga)) | «lo recomendado y las ventas de eleventa» | Los puntos 1 (aviso de lo cambiado en eleventa con el POS mandando) y 2 (lo que quedó negativo en eleventa) ya, y también el 3: las ventas cobradas en eleventa, al historial del POS |
| **D13. Devolución parcial de una promoción** (A13-02) | «recomendado» | Se recalculan las promociones (3×2, segundo a mitad); el mayoreo, como eleventa mientras convivan |
| **D15. La meta de memoria del servicio** (A4-01) | «la principal tiene memoria de sobra, pero la caja 2 no, aun así 500 no creo que sea problemático y más importante sería cuidar los recursos del cpu, aun así anota medir aunque dudo que se pueda hacer pronto» | La meta sube a unos 500 MB; importa más cuidar el procesador. Medir queda anotado, sin fecha |
| **Apéndice B: F1 y F2 en el cobro** (A1-02) | «Sí a las tres (Recomendado)», el 2026-12-11 | F1 y F2 son del cobro solo después de F12, no tras un clic o un Tab (hecho en #415) |
| **Apéndice B: Esc en el cobro** (A1-03) | La misma respuesta, el 2026-12-11 | Esc quita también la tarjeta, la transferencia o el crédito agregados en ese cobro (hecho en #415) |
| **Apéndice B: avisar al cerrar el turno** (A2-04) | La misma respuesta, el 2026-12-11 | Al cerrar el turno se avisan las impresiones por cobrar de toda la sucursal, sin bloquear (hecho en #415) |
| **El catálogo y recibir, juntos** (A0-01) | «al prender uno se prenden los dos» | Reemplazados por el único «Interruptor con eleventa» (hecho en puente PR 3, `d7e79348`) |
| **El central por `https://`** (AD-01, punto 3 de su arreglo) | «https me parece bien» | `https://` se acepta, con la validación normal del certificado; `http://` sigue solo en NetBird o la misma PC. En `main` con el #324 |
| **Las pruebas del puente en el CI** (A3-01) | «Opción a» | Firebird corre en el CI (hecho en ola 2J, #353–#409) |
| **Los pasos propios del central:** 6 (el cuadre), 8 (el servidor de verdad) y 9 (encenderlo) | «sí, arráncalo si ya se puede» | Cuadre `6a`–`6f` y tope (#335, #339, #349, #350, #416), simulador (#425), panel `P1a`–`P5` (#421, `016755b6`, #430–#433) y scripts de instalación/operación `P6` / paso 8 (#439 `4ef59b99`) ya en `main`. Falta despliegue físico en la VM ARM64 + NetBird + TLS y paso 9 (encenderlo con `"Central": { "Activo": true }`) |
| **Una red aparte para los celulares de los empleados** | «no hace falta por ahora pero es algo que se debe cubrir» | Queda como pendiente, no como tarea ([pendientes](#pendientes)) |

Las tres preguntas de teclado del
[apéndice B](auditorias/auditoria-2-informe.md#apéndice-b--otras-preguntas-para-el-dueño) las contestó el 2026-12-11,
en la sesión del coordinador, al arrancar la ola 3.

**Siguen abiertas:** D14 (cuándo las propuestas; mientras, vale lo recomendado: después de los arreglos de la sección 1 del
informe), la fecha para prender el central y la de la parte B.

### 2026-12-05: el efectivo, exacto (sin redondeo al peso)

En la tienda, una venta con 50 centavos se cobró al peso de arriba, y así se anotó en eleventa. El dueño: eso no debe pasar, lo
único que se redondea son las impresiones. El «redondeo al peso» de la fase 3 se había anotado como decisión suya («Al peso,
excepto las impresiones»), pero se entendió al revés. Aprobó «Sí, cobrar exacto».

| Qué | Qué quedó | Estado |
|---|---|---|
| El cobro en efectivo | Exacto, al centavo, en la caja, sin conexión y en el celular (la cotización del servicio manda; la app ya no tiene su espejo del redondeo). F12 no cambia | Hecho; en la tienda, con el siguiente instalador |
| Lo que se regresa | Las devoluciones y las cancelaciones, exactas; los abonos y el saldo a favor, exactos (ya no «en pesos») | Hecho |
| Las impresiones | Con su «Redondear el precio a» de la configuración de la impresora, como siempre | Sin cambio |
| Lo que ya se cobró al peso | Sin migración: lo nuevo guarda cero. Su ticket, el corte, los reportes, eleventa y el central lo siguen mostrando. Cancelarla regresa lo cobrado; una devolución parcial regresa lo devuelto sin pasar de lo que entró, y la que completa el ticket lleva el redondeo. Lo que una caja de antes cobró al peso sin conexión se guarda como se cobró | Hecho |

Detalle en la [fase 3](fase-3-precios-clientes.md#1-mayoreo-y-redondeo).

### 2026-12-06: mejorar documentos que llegan en foto (estudio)

El dueño pidió mejorar las fotos y capturas de documentos que mandan los clientes: hoy se recortan y giran a mano en Word, y lo ideal
sería centrarlas como las apps de escaneo, sin buscar la perfección. La propuesta: dentro de «Capturas», las fotos (lo que no parece
captura) se enderezan, se ponen al derecho, se recortan a la hoja y se aclaran: sin sombra, sin grano, sin el tono amarillo de la luz y con la
letra más nítida, también las oscuras o de cámara mala. `M` quita o pone la mejora de una, y el
recorte va con `\piccrop*` para corregirlo en Word. La perspectiva (las cuatro esquinas) queda para después. El prototipo acierta con
once fotos sintéticas; falta probarlo con fotos reales en la caja. [Propuesta](propuestas/mejorar-documentos.md), por decidir.

### 2026-12-06: mejorar documentos en foto, entrega 1 (el cálculo)

La entrega 1 de [la propuesta](propuestas/mejorar-documentos.md) (PR #363, con las correcciones C1 a C5 de la revisión). Es solo el
cálculo, sin pantalla: la herramienta «Capturas» todavía no lo usa (entrega 2).
- **`MejoraDeDocumento` (Nucleo):** decide si es la foto de una hoja (con mesa en los cuatro lados, o papel con tinta en renglones y un
  defecto medido) y qué le hace falta. Lo demás devuelve null y va con los mismos bytes.
- **`DocumentosEnFoto` (Impresion):** lo dibuja a tamaño completo en una pasada (enderezar, al derecho, `R`, gris, la hoja con su
  margen del 6 %) y lo aclara solo dentro de la hoja. JPEG 92 si llegó en JPEG; hasta 25 MP.
- **Las pruebas** dibujan hojas con letras de verdad, y también lo que no se debe tocar: página limpia, dibujo, invitación, recibo con
  encabezado, tabla acostada, fondo de seguridad, las capturas de prueba y una hoja bien fotografiada.
- **Revisión (R1 y R2):** un diseño derecho y de luz pareja (fondo pastel, kraft, gris, rosa, una tarjeta sobre color) no se toca
  aunque su fondo mida «tono», «oscura» o «grano», tampoco una tarjeta gris o kraft sobre un fondo liso (R3): en los dos caminos
  hace falta que esté chueca o con sombra. Y un JPEG con giro en su EXIF sale mejorado en JPEG.

### 2026-12-07: ↑ ↓ al salir de la familia desplegada

El dueño, en el modo extendido: con la familia desplegada, ↓ pasa del último valor al producto de abajo, pero ↑ ya no regresa al
último valor: salta al de arriba de la familia, y si uno se pasa tantito no puede volver rápido. La causa: con el cursor en cualquier
renglón (abajo de la familia o en el suyo), cada flecha lo regresaba primero a lo que agrega Enter, y de ahí daba su paso. Por eso
tampoco se podía bajar del renglón de abajo ni subir por encima de la familia.
- **Ahora** el cursor solo se recoloca si ya no está a la vista, o si lo escrito cambió y no estaba en uno de los valores. Con lo
  mismo escrito, ↑ ↓ siguen desde donde está.
- **También Enter y Ctrl+Enter:** con la familia desplegada y el cursor en otro renglón, agregan o apartan ese renglón (antes, lo
  que agrega la familia). En el renglón de la familia, Enter sigue agregando lo que dice su renglón.
- **Igual que antes:** escribir dentro de la familia la filtra y lleva el cursor a lo que queda, aunque esté en otro renglón; la
  cantidad («3», «3*») se escribe como siempre, y el modo compacto no cambia.

### 2026-12-07: el doble clic en F2 agrega solo esa tarjeta

El dueño: recién impresa, con el mouse en la mano, el doble clic no la agregaba al ticket. La causa: F2 abre con la lista guardada y la
confirma con la caja principal; si llegó una impresión después de guardarla (justo lo recién impreso), el primer intento de agregar se
rechazaba con «La lista cambió al abrir F2: revisa y vuelve a dar Enter», y los dos clics del doble clic la elegían y la quitaban.
- **Ahora** el doble clic compara la tarjeta como se veía al darle el doble clic contra la lista confirmada: igual, entra; cambió de
  precio, lo dice y el siguiente la agrega; ya no está o sin la caja principal, no entra. Los mensajes no hablan de Enter.
- **Solo esa tarjeta** entra al ticket y **F2 sigue abierto** («En el ticket» en la tarjeta y una línea abajo); lo elegido con Espacio
  se queda para Enter (el dueño lo aprobó ese día).
- **Los dos clics en la misma tarjeta:** si una nueva recorre la lista entre uno y otro, no se agrega nada.
- **Un clic señala, no elige** (el dueño: «asegúrate que señalar signifique que pueda usar flecha al lado para ver la info»): el
  cursor queda en la tarjeta; → o su flecha abren el desglose y Esc o ← lo regresan; S, Enter y Espacio son para ella. Eligen Espacio
  y la palomita. Con nada elegido fuera del ticket, «Agregar al ticket» y «Servicio» son para la señalada, como Enter y S. Así clic en
  una, clic en otra y S marca solo la segunda (antes las marcaba juntas, con el mismo precio).
- **La señalada, cuando ya hay impresiones en el ticket** (revisión C1): Enter y los botones nunca toman una que ya va en el ticket
  (quitarle la palomita la saca) y solo toman la que el cajero señaló en esa vez (clic, ↑ ↓ o su flecha), no la que F2 enfocó solo.
  Para el teclado, lo único distinto de antes: abierto F2 desde un ticket, pasar a otra tarjeta y dar Enter ahora la agrega; antes
  cerraba sin agregarla.

### 2026-12-09: la temporada vacacional en la matriz (depuración, conteo, fotos y temporada)

El dueño pidió aprovechar la temporada vacacional (del 19–20 de diciembre al 5 de enero; fechas aproximadas) para
avanzar la depuración y el conteo de la base de eleventa de la matriz y, también, la unión con el central. Pidió además
ahorrar pasos sin dejar de recorrer toda la tienda. Lo que se decidió (el detalle, con los datos de la tienda, está fuera
del repositorio):

| Qué | Cómo | Estado |
|---|---|---|
| El conteo | Con el celular ([el conteo hacia eleventa](propuestas/conteo-del-celular-a-eleventa.md)), en un solo recorrido por zonas de la tienda y no por departamento: los departamentos de eleventa no reparten el trabajo y los nuevos esperan al central. Con la tienda abierta, en las horas tranquilas. Cuenta y acepta el dueño; con una persona, lo que no alcance en el periodo sigue en enero, de lo que más importa a lo que menos | Por hacer |
| El toque | Cada producto se toca una vez: se cuenta completo en una sola lista (las listas no se suman), se le toma la foto si no tiene, y lo que pide una decisión del dueño se aparta para resolverlo en la PC. Ningún producto detiene el recorrido | Por hacer |
| Lo pequeño que se vende suelto | En su propia lista y en ratos tranquilos. Primero se ordena: se separa lo mezclado y se acomoda lo regado. Los paquetes abiertos se rearman con su cuenta exacta y se sellan, y después se cuenta lo que queda suelto. Sin comprar nada | Por hacer |
| Lo que ya se usa y lo nuevo | El conteo con el celular ya funciona en la matriz: las listas se aceptan en la caja principal y «Mandar los conteos a eleventa» está prendido. Se prendió el 2026-11-29 siguiendo la guía de ese día (tres productos); el dueño confirmó que funcionó. La entrega 4 de [la propuesta](propuestas/conteo-del-celular-a-eleventa.md) no se hizo: en la tienda no hay un eleventa de ensayo. Todavía no es periódico, y el recorrido es el primer conteo completo de la tienda. Lo nuevo es recorrerla toda, por partes y sin día D, con las fotos en el mismo toque; se prueba el 19–20 de diciembre en una estantería. Antes, una sesión ensaya una lista grande con una copia en la PC de desarrollo, y el dueño revisa en eleventa el kardex de un ajuste del POS | Por hacer |
| Si algo no cuadra | Primero, listas del tamaño de las que ya funcionaron; si no basta, se apaga el interruptor y se sigue con la lista por capturar | — |
| El aviso «ya contado hace poco» | Al abrir una lista en la caja, cada producto con un conteo del celular aceptado en los últimos 14 días dice cuándo y cuánto. Solo avisa: no cambia cómo se aplica | Por hacer, para el instalador del 19–20 |
| Teclear en eleventa | Con el interruptor prendido no hace falta. Si se apaga, o para un producto que eleventa no tomó: ningún ajuste a mano, salvo sin nada de ese producto en camino a eleventa, y tecleando la diferencia de la lista sobre lo que eleventa dice en ese momento (auditoría 2, A11-55) | — |
| Los nombres | El dueño los corrige a mano en eleventa, desde la PC y con la foto del producto, sin regresar al anaquel. Lo que el POS aún no lee sigue como mejora del POS | En curso desde el 2026-11-27 |
| Los servicios | Se marcan «no usa inventario» en eleventa, primero uno. La mercancía no | Por hacer |
| Las fotos y la temporada | Las fotos se toman en el mismo toque del conteo (la app escanea dentro de «Fotos de productos» desde la 0.5.12). Lo de Navidad se cuenta y se fotografía al quitar la mesa, y la temporada se termina después del 1 de enero | Por hacer |
| Lo que no se contó | Al final, la lista de lo que tiene existencia en eleventa y no se contó, sacada de las listas aceptadas del POS (una copia de su respaldo, leída solo en las listas y borrada al terminar; fuera del repositorio), cuando termine el recorrido; el dueño decide cada uno | Después del periodo |
| El central | No se enciende en el periodo. Lo que se limpie en la matriz es lo que tendrá su catálogo ([catálogo único, decisión 1](propuestas/central-catalogo-unico.md#1-el-catálogo-maestro-es-el-de-la-matriz)). Los departamentos se ordenan desde el central | — |
| La tienda | En la matriz, mientras se cuenta, no se instala nada que toque el conteo, el puente ni la conexión de los celulares. Lo demás va en un instalador de fin de semana, con el sí del dueño | — |

### 2026-12-04: terminar el puente con eleventa

El dueño pidió el 2026-12-04 que se note todavía menos la diferencia entre usar el POS y usar eleventa. Aprobó el diseño
(«Aprobada») y sus maquetas («Aprobadas»), con el visto bueno de la sesión que fusiona ([diseño](propuestas/puente-terminacion.md)).
El código arrancó el 2026-12-11 (el dueño: «Sí, arráncalo») y **los 5 PR ya están fusionados en `main`** (#413, #414, `d7e79348`, #434, #437), más el cuadre del puente en el corte (#427).

| Qué | Cómo | Estado |
|---|---|---|
| Los nombres | Cada producto tiene su nombre en el POS, y eleventa conserva el suyo: cada variante lo guarda aparte («En eleventa: …» en la ficha). Renombrar o agrupar aquí no toca eleventa, así que se puede siempre. El POS escribe el nombre en eleventa solo al darlo de alta. Si cambia en los dos lados, se queda el del POS (respuesta del dueño): lo que se corrige en eleventa sigue llegando a lo que no se renombró aquí | Hecho (PR 1, #413) |
| Agrupar y separar | «Mover a otro producto…», en la ficha: la variante se va a otro producto del mismo tipo con su precio, sus códigos, su existencia y sus presentaciones, y toma la marca, el departamento, el impuesto y la clave SAT de su nuevo producto. «A un producto nuevo» la separa. En eleventa no cambia nada | Hecho (PR 1, #413) |
| La bandeja | Cada guardado encola lo suyo, lo encolado se manda siempre y la lectura no pisa lo pendiente en ningún modo. Los departamentos bajan a eleventa solo en un alta (respuesta del dueño: «Solo en altas») | Hecho (PR 2, #414) |
| Un solo interruptor, temporal | «Interruptor con eleventa», uno por sucursal: reemplaza a «El POS manda en el catálogo» y a «Recibir mercancía en el POS». Se prende con Alt+E en seis pantallas, con el permiso de cada una (respuesta del dueño: «El de la pantalla»): la ficha, «Agregar inventario», «Recibir mercancía», «Compras y notas», «Recibir con factura» y «Abrir un paquete». Avisa qué no hacer en eleventa, pone un «!» en Ventas y se apaga solo. «Mandar los conteos a eleventa» sigue aparte | Hecho (PR 3, `d7e79348`; cubre A0-01 y A11-53) |
| Abrir un paquete | En el POS, con el interruptor prendido (respuesta del dueño: «En el POS, ya»): en eleventa, dos ajustes en una sola transacción | Hecho (PR 4, #434) |
| Altas y paquetes | El POS da de alta en eleventa lo que se crea aquí, aunque el interruptor esté apagado, con su «Nombre en eleventa», y después le manda la existencia que ya tiene. En «Recibir con factura», la casilla «Producto propio en eleventa»; al convertir una caja que ya existe, «Preguntar cuántas hay». Se quita «Darlo de alta aquí» de Ventas (el dueño: «esa función no la necesito») | Hecho (PR 5, #437) |
| Cuadre del puente en el corte | Cobrado en eleventa + renglón de cuadre de punta a punta en el corte del día (A9-56 y A11-56) | Hecho (#427) |

**Cuándo:** los cinco van dentro de 2E y antes del central (respuesta del dueño: «Sí, antes del central»). Antes del código, un PR
de documentos. Del primer PR de 2E salieron A0-01, A11-53 y A11-03, que entran con los PR 2 y 3. Con el PR 3, «al prender
uno se prenden los dos» (A0-01, [arriba](#2026-12-03-lo-que-decidió-el-dueño-sobre-la-auditoría-2)) queda en un solo interruptor.

**Las otras respuestas del dueño:** si eleventa no contesta al prender, «Prender con aviso»; «Compras y notas» va bajo el
interruptor junto con «Recibir mercancía» («Las dos»); «Recibir con factura» con el interruptor apagado pregunta al recibir
(«Preguntar al recibir»).

**Decidido sin el dueño, por revisar** (la lista completa, en la sección 12 del diseño): los tiempos del interruptor (se apaga 5
minutos después de salir de sus pantallas o tras 15 sin guardar nada), renombrar y agrupar con el interruptor apagado, las altas
aunque esté apagado y la existencia inicial como ajuste relativo después del alta. Y, del 2026-12-11 (la sesión que fusiona, al
revisar el modelo): al agrupar, la foto, el lugar en el exhibidor, las temporadas y las promociones son de la variante y se van
con ella; el producto que queda vacío se desactiva sin nada.

**Se le avisa, sin preguntar:** un producto que se renombra en el POS ya no toma las correcciones de nombre que se le hagan en
eleventa (la depuración de nombres).

**Por observar en eleventa,** un sábado o domingo, con el producto de prueba o sobre la copia: la sección 8 del diseño.

### 2026-12-25: cierre de olas 2 y 3, puente, central, panel y temporada vacacional

Cierre documental contra `origin/main` en `4ef59b99` (POS, hasta PR #439 y PR #440) y `ab7e3b4` / `v0.5.13` (Android). Inventario completo de los 130 hallazgos y sus evidencias en [auditorias/auditoria-2-revision.md](auditorias/auditoria-2-revision.md).

| Frente | Qué quedó en `main` (`4ef59b99` / `v0.5.13`) | Pendiente / «decidido, por revisar» |
|---|---|---|
| **Ola 2 (`2A`–`2G` + `2J`)** | #355 (`2A`), #358 (`2B`), #361 (`2C`), #354 (`2D`), #357 / #371 / #384 / #388 / #390 (`2E`: puente y D12 historial), #356 / #359 (`2F`: respaldos cada hora, salida no-cero, estudio Drive), #365 / #369 (`2G`: sesión por usuario, TLS fijado, DPAPI Windows, latido y firma), #353–#409 (`2J`: Firebird en CI). | `A11-01` observación física en eleventa de ensayo en tienda; activar TLS real en PCs de la tienda y definir Drive manual/automático (`D8`). |
| **Ola 3 (`3A`–`3G`) y F2 miniaturas** | `3A` (#415, #436: `F1`/`F2`/`Esc` en cobro, foco al imprimir, retención de `Tab` en modales, refresco 15 s de impresiones, tiempos en espera y nombres cortos), `3B` (#428: teclado en listas de Inventario/Compras/Órdenes), `3C` (`6c12baee`, `a7ddbc6f`, `aae45422` Solo emparejar, #417, #435, #429), `3D` (`7da97266`, #419), `3E` (#418, #422), `3F` (`29b3e1e3`, #423: huella en bitácora y «Para revisar hoy»), `3G` (`983ea693`, #420 `/api/estado`, #426 memoria/WAL/WebView2), y #440 (`aced184a`: `MiniaturaChica` JPEG 120 px separada del caché LRU de 64 MB de originales PNG + recuperación en `Ctrl+Espacio`, `MiniaturasEnF2Tests.cs`). | **`A9-05` (`decidido, por revisar`):** los 22 permisos que admiten «Con autorización» requieren ventana/autorización explícita (`29b3e1e3`, `ConAutorizacionSoloConVentanaTests.cs`). **Brechas locales que quedan abiertas:** `A1-09` parcial (atajos en `AvisoImpresion.razor`, `_ultimo` en `Ctrl+U` y teclas rápidas generales en `caja.js`; `F7`/`F8` y `TurnoDeOtro` ya cubiertos), `A2-07` parcial (barra de cobro y aviso del lector), `A6-19` (`ApiTraspasos.cs` provisional y `AgenteImpresion` Parte B), y Android `Conexion.kt` al volver de segundo plano (`v0.5.13` aún espera al siguiente tick). Más los puntos físicos de Parte B / Ola 4 (`A1-01` visual, `A1-08`, `A3-02`, `A4-01`, `A4-05`, `A8-03`) y bloqueos externos en GitHub (`A6-01`..`04`, `07`, `08`). |
| **Central (`6a`–`6f`, Paso 7 M10c, Panel `P1a`–`P6`)** | Cuadre completo `6a`–`6f` y tope por sucursal (#335, #339, #349, #350, #416); Simulador Central + candidato 2B (`ServicioSinBase.cs`) + prioridad catálogo en bandeja + remanentes 1C/1D (#425); Panel de solo consulta `P1a`–`P5` (#421, `016755b6`, #430–#433); y scripts/hojas de instalación y operación Oracle Cloud ARM64 `P6` / Paso 8 (#439 `4ef59b99`: `instalacion/central/*` + `InstalacionCentralTests.cs`). | Pendiente externo: despliegue y medición física en la VM ARM64 real de Oracle Cloud + NetBird + TLS y encendido (Paso 9). |
| **App Android `v0.5.13`** | #47 (`2G` TLS fijado), #49 (`3E1`), #50 (`3E2` + R1/R2), #51 (docs), #52 (`v0.5.13` publicada en `ab7e3b4`). | Reintento inmediato de latido al volver del segundo plano (`Conexion.kt`). |
| **Temporada vacacional (`2026-12-09`)** | Guía operativa lista fuera del repositorio en `Documents/TPV/guia-recorrido-tienda.md` (conforme a §A4 del plan vacacional y regla 3.9, sin datos reales). | Ejecución del recorrido por zonas en la matriz y cruce final. |

**Puntos marcados «decidido, por revisar» vigentes en este cierre** (para confirmar con el dueño cuando toque):
- **`A9-05`:** las 22 acciones con «Con autorización» exigen ventana o autorización explícita (`3F PR 1`, `29b3e1e3`).
- **Central (`propuestas/central-panel.md`, `central-cuadre.md`, `central-subida-y-cuadre.md`):** vista inicial en el panel con tiendas que aún cobran en eleventa; regla de cierre/desfase del cuadre.
- **Terminación del puente (`propuestas/puente-terminacion.md` §12):** tiempos de apagado automático (5 min sin pantalla / 15 min sin guardar), altas en eleventa con interruptor apagado, agrupación moviendo datos de la variante, herramientas de golpe bloqueadas.
- **Respaldos y 1C/2F:** tope de 5 GB por carpeta, retención de 7 días todas y 1/día después, 2 fallas de migración antes de detenerse.
- **Compras / costos:** si el flete entra o no al costo (`A13-57`), y los puntos de «decidido, por revisar» del turno propio y del módulo de impresión (secciones arriba).

## Recomendaciones

Lo que se propuso y el dueño dejó para después. Se retoma cuando toque, sin volver a preguntar lo que ya se contestó.

| Recomendación | Por qué | Estado |
|---|---|---|
| **Pedir el PIN para administrar usuarios:** el de quien entró, una vez al abrir «Usuarios y permisos», válido mientras esa ventana siga abierta. Lo mismo para quitar una PC y aplicar la calibración de la impresora, que con la Configuración nueva (entrega 7) ya no piden PIN | El servicio confía en la caja para saber quién es el usuario: con la llave de una caja y el id de un usuario (las fichas lo dan) se le podría cambiar el PIN o los permisos a otro, por ejemplo al dueño, sin saber el PIN de nadie. La solución de fondo es que el servicio dé una sesión al entrar y la pida en cada llamada | ~~No por ahora (dueño, 2026-10-15)~~ **Lo cambió el dueño el 2026-12-03** (D1 de la auditoría 2, «la recomendada»): lo mínimo ya, el PIN para usuarios y permisos, quitar un equipo y enlazar el central, y la llave del celular sin administración; la sesión completa, antes de prender el central. Enlazar con PIN llegó con el #324; lo demás todavía no está en el código ([decisiones](#2026-12-03-lo-que-decidió-el-dueño-sobre-la-auditoría-2)) |
| **En el piloto, las devoluciones en eleventa** (salvo las ventas de la caja 2 del turno en curso, que el puente escribe como eleventa): las demás se hacen en el eleventa abierto en la misma caja y la lectura las trae sin efectivo | Cuatro revisiones del puente siguieron encontrando fallas justo en devolver en la caja 2 tickets de otro turno y en anotarlas a mano en eleventa; lo simple ya está sólido. Contradice la decisión del 2026-10-12 (ida y vuelta), por eso no se cambió | ~~Por decidir (2026-10-17)~~ **Decidido por el dueño el 2026-12-03** (compuerta de la auditoría 2, P3): se queda como ya funciona. En el POS solo se devuelve lo del turno de eleventa que sigue abierto (con el turno propio, el del puente); lo de otro turno o de otra caja, en eleventa, y llega con la lectura (`LecturaEleventa.cs`, `DevolucionesDeIdaYVuelta`; [migración](migracion-eleventa.md#el-turno-propio-2026-11-28)) |
| **La clave de Firebird, más protegida:** hoy va en la variable de entorno del servicio (decidido así), y esa variable la puede leer cualquier cuenta de Windows de la caja 2 (así guarda Windows lo de los servicios). Se podría guardar cifrada para la PC (DPAPI, como la llave del servicio), en un archivo que solo lean el sistema y los administradores | Es la clave de `SYSDBA` de la base de eleventa: con ella se puede leer y cambiar todo. En la caja 2 entran el cajero y el encargado con la misma cuenta de Windows | Propuesta (2026-10-25, piloto alfa), sin hacer: se sigue con la variable de entorno |
| **Proteger del lector de teclado los demás campos de dinero y cantidades que se guardan con Enter:** el precio (Ctrl+E), el descuento (Ctrl+D), el precio del artículo común y de la alta rápida, ajustes y mermas, abrir un paquete, las compras, los precios de la temporada y de las promociones, el fondo al abrir el turno | Una ráfaga del lector ahí se guardaría como un número enorme; antes solo lo evitaban «Pagó con» y el abono, «Agregar inventario», «Efectivo contado», lo contado y F7 y F8. Hecho con `data-numero` en el precio de Ctrl+E, «Cuánto» de Ctrl+D, el precio y la cantidad del artículo común, el precio de la alta rápida, las compras (las cantidades y el importe del renglón, la tabla del conteo y los números de la revisión de la nota), los precios de la temporada, el precio especial, «lleva», «paga» y el porcentaje de las promociones, y también «Cambiar precios» (Productos). Ajustes, mermas y abrir un paquete ya lo tenían (`data-rafaga`, auditoría del 2026-11-04): ahí el código es el siguiente producto. El fondo, sin caja.js, con corte.js, como «Efectivo contado» (`DineroSinLector`); el alto de 8 cifras que ya tenía se queda. Ninguna regla del cobro cambia | Hecho (2026-11-09; decidido, por revisar) |
| **El PIN para cerrar el turno:** revisar después del piloto si se queda | El dueño lo pidió el 2026-11-20 como provisional ([corte y «Salir»](propuestas/corte-y-salir.md)): se evalúa con lo que pase en el piloto (cuánto estorba al irse, si alguien lo olvida o se bloquea) | Por revisar después del piloto (2026-11-20) |
| **Del corte y «Salir»** (las recomendaciones de la [propuesta](propuestas/corte-y-salir.md#recomendaciones-para-después)): el aviso de un turno que viene de otro día, la utilidad por cajero, «Salir» también en «Productos e inventario, sin abrir turno», «Cerrar la caja» con una tecla y el corte por correo | No entraron en los dos PR del 2026-11-20 | Para después (2026-11-20) |
| **El encabezado del ticket con los datos de la tienda:** si el encabezado está vacío, armarlo con el nombre, la dirección y el teléfono de Configuración → Tienda | La dirección y el teléfono se guardan (entrega 7) pero no salen en ningún lado; el encabezado se escribe a mano y normalmente ya los trae | No por ahora (dueño, 2026-10-15) |
| **El código de Control Print en el registro de Windows:** que solo lo puedan leer el servicio y los administradores (ahora va en la clave del servicio, `HKLM\SYSTEM\CurrentControlSet\Services\PapeleriaPos`, valor `Environment`) | La revisión del PR #146 sospecha que los usuarios locales de la caja 2 lo pueden leer; es el mismo caso que la clave de eleventa (`Eleventa__Clave`), así que se arreglarían juntas | Por revisar (2026-10-29) |
| **Que el servicio no cree una tienda nueva si tiene respaldos de una tienda:** que `/api/alta/tienda-nueva` se rechace mientras su carpeta de respaldos tenga un respaldo con una tienda, y mande a «Restaurar un respaldo» (con la base vacía, el script `restaurar.ps1` de «Si la base se daña»). Reinstalar a propósito con «Borrar también los datos» tiene que seguir funcionando: esa opción se lleva también la carpeta de respaldos | Una caja ya dada de alta ya no crea la tienda si su caja principal amanece con la base vacía, pero la caja del navegador (la de desarrollo, en la PC del servicio, que nunca se da de alta; decisión de la instalación desde cero) todavía puede: abriendo a propósito http://localhost:5080 en esa PC se crearía otra tienda encima de una base que se movió o se borró, y después la caja de Windows se daría de alta con ella. No se cambió (segunda revisión independiente, 2026-10-31): hace falta abrir el navegador a propósito, y la idea toca cómo se reconoce un respaldo | Por decidir con el dueño (2026-10-31) |
| **Los costos de «Agregar inventario» fuera de la bitácora:** que el renglón diga qué se agregó y que cambió el costo, sin el monto («Costo: $X → $Y» y su monto), como ya los costos de las impresiones | La bitácora la lee quien tiene «Consultar la bitácora» (el encargado, de inicio) aunque no tenga «Ver costos, utilidad y margen»: los costos de los productos se leen ahí. La revisión independiente del 2026-10-31 lo encontró con los de las impresiones, que ya no llevan montos; este se dejó como estaba para no cambiar hoy lo de inventario | Por decidir con el dueño |
| **Borrar la miniatura de una CURP o un acta reconocida como servicio:** hoy se guarda como la de cualquier impresión, con los datos del cliente | Lo propuso la [propuesta de servicios](propuestas/servicios-en-las-impresiones.md); el dueño lo deja para una sección propia de los datos de los clientes, de alcance más grande | Pospuesto (dueño, 2026-11-28) |
| **Medir el tiempo de los servicios** (un temporizador, o los minutos tomados solos de la primera a la última hoja) | Para saber si un servicio se cobra por debajo de lo que se lleva de atención | Descartado por ahora (dueño, 2026-11-28) |
| **Medir la memoria de las miniaturas de Control Print en la caja 2:** el servicio guarda hasta 300 y la caja hasta 400, por cuántas son y no por cuánto pesan | Son chicas (las de Control Print), pero en la caja 2, con pocos recursos, hay que ver cuánto ocupan en un día de mucho trabajo antes de dejarlas así ([lo que se revisa en la tienda](pruebas-en-tienda.md#control-print-en-la-caja-2-sus-tarjetas-y-la-cola-de-la-caja-2)) | ~~Por medir en la tienda (2026-10-29)~~ **Ya no aplica:** Control Print se desinstaló el 2026-11-30 (dueño) y el servicio de la tienda nunca se configuró con él |
| **Juntar en una sola instrucción las lecturas y escrituras de cada venta a eleventa:** hoy son 191 viajes con 3 renglones y 317 con 10 (eran 241 y 514); juntas serían unos 40–50 | Con un Wi-Fi de 10 ms, una venta de 3 renglones sigue pasando de los 2 s y sale con el folio de la caja. Primero medir el ping real de la caja 2 y probar con Firebird 2.0.1 (auditoría, 2026-11-04) | Después del ensayo |
| **Decir cuál fila de eleventa detiene la lectura:** una sola fila rara la detiene toda, y el chip avisa a los 15 minutos, pero no dice qué producto es | Saltarla podría tomarse como producto borrado, y no es un cambio chico. La base real no tiene ninguna (auditoría, 2026-11-04) | Pospuesto |
| **Sin conexión, decir de cuándo son los precios de la copia** | Es un dato nuevo que guardar y enseñar (auditoría, 2026-11-04) | Pospuesto |
| **En la caja 2, que los avisos no culpen a «la caja principal»:** su servicio está en su misma PC | Son muchos textos, y cambiar solo algunos los dejaría incoherentes (auditoría, 2026-11-04) | Pospuesto |
| **Del cobro en el celular** (2026-11-22): un turno propio del celular con su corte (hoy entra en el de una caja); un permiso «Cobrar desde el celular» y la sesión del celular en el servicio cuando haya más de un celular. (Imprimir su ticket ya se hizo el 2026-11-26: [paso 11](celular-como-caja.md#11-imprimir-el-ticket-de-lo-que-cobra-el-celular-2026-11-26)) | Hasta que el celular no sea solo del dueño | Para después (2026-11-22) |
| **Del ticket de lo que cobra el celular** (2026-11-26): que el celular elija en qué caja sale si no es la del turno donde entró; que lo que va en camino a la ventana de una caja sobreviva a un reinicio del servicio; preguntarle a la impresora de red si tiene papel antes de cobrar; un aviso en la caja («Se imprimió el ticket 000123 de Celular de Luis»); el interruptor por caja y no por sucursal; abrir el cajón desde el celular | No hicieron falta para la sucursal 2 (una PC, una impresora, solo efectivo): el ticket sale en la caja del turno, sin abrir el cajón, y si no sale se pide otra vez sin motivo | Para después (2026-11-26) |
| **El conteo con el celular, reportado a eleventa** (2026-11-27; el siguiente hito después del ensayo en la matriz): hoy no se puede (el POS rechaza el conteo en el piloto, el puente no escribe ajustes de inventario y la app no manda la lista). El plan propone abrirlo por etapas: primero la lista de diferencias para capturar a mano y después que el POS escriba cada diferencia en eleventa como un ajuste ([propuesta](propuestas/conteo-del-celular-a-eleventa.md)) | Eleventa sigue siendo el oficial y la tienda ya captura sus conteos a mano, producto por producto. Escribirle al inventario de eleventa es lo más delicado del puente: va con interruptor, contra copias primero y con respaldo | Hecho hasta la entrega 3 (2026-11-27: el POS ya manda el conteo, con el interruptor apagado de fábrica); faltan los ensayos en la tienda (entregas 4 y 5) |
| **Comparar la hora de la caja 2 con la de eleventa** | Pide una consulta nueva en la lectura, y no se puede validar entre semana (auditoría, 2026-11-04) | Pospuesto |
| **Reimprimir un ticket cancelado o con devolución sin que salga como si nada** | Pide campos nuevos y cambiar el diseño del ticket. La reimpresión ya queda en la bitácora (auditoría, 2026-11-04) | Pospuesto |
| **Una venta sin conexión con otro precio y factor fraccionario:** puede dar un centavo de diferencia, y si cruza el peso no sube («Faltan $1.00») | Pide mandar y fijar el importe por línea. Ya se ve y se puede marcar en el chip (auditoría, 2026-11-04) | Pospuesto |
| **Del dueño: el repositorio está público en GitHub.** Si no fue a propósito, recomiendo hacerlo privado: `gh repo edit Marioalr/papeleria-pos --visibility private --accept-visibility-change-consequences`. Lo ya publicado pudo copiarse, los minutos de Actions vuelven a contar (`pruebas.yml` ya lo espera) y conviene revisar también `papeleria-pos-android` y `TPVCA`. Si se queda público, hay que sacar a un repositorio privado los números del negocio, la red, las cámaras y la IP | Los documentos lo tratan como privado (auditoría, 2026-11-04) | Lo decide el dueño |
| **Del dueño: una transferencia rechazada, ¿se quita de lo vendido o pasa a la cuenta del cliente?** Hoy sigue en lo vendido y en «Transferencia», y el corte del día dice aparte cuánto no llegó. Recomiendo dejarla así, porque la mercancía ya salió, y cobrarla por fuera | Si se rechaza otro día, no aparece en el corte de hoy (auditoría, 2026-11-04) | Lo decide el dueño |
| **Del dueño: cambiar el precio debajo del costo (Ctrl+E) no revisa «Vender debajo del costo»,** aunque la pantalla y los comentarios lo prometen. Recomiendo incluirlo, con el permiso que ya existe (o puede o no puede). La otra opción es corregir la pantalla | Agregaría un alto al cobrar para quien no tiene ese permiso (auditoría, 2026-11-04) | ~~Lo decide el dueño~~ **Superada el 2026-11-22:** «Precio y descuento» es una sola ventana (Ctrl+D o Ctrl+E); bajar el precio es descuento y pasa por «Vender debajo del costo», y subirlo es «Cambiar precio» (`Descuento.razor`, `RegistroCaja.cs`; [precio y descuento](#2026-11-22-precio-y-descuento-en-una-sola-ventana-el-porcentaje-y-f1f2-en-el-cobro)) |
| **Cambiar un valor de `appsettings.json` frena la actualización de todas las PC** (se sale con `-Forzar`) | Pide una huella nueva en `armar-paquete.ps1` y `actualizar.ps1`, que aquí no se pueden correr. Ese archivo casi no cambia (auditoría, 2026-11-04) | Pospuesto |
| **Con Telegram en pausa, la pantalla sigue ofreciendo «Pedir por Telegram»** | Conviene ajustar esos textos cuando se decida qué pasa con Telegram; uno de ellos está en la pantalla de impresoras, del PR #155 (auditoría, 2026-11-04) | Pospuesto |
| **Del dueño: que eleventa abra una base restaurada.** El ensayo restaura el `.fbk` del servicio a un archivo nuevo y revisa el 0 (solo si el dueño acepta esa copia junto a la base), pero nadie ve que eleventa la abra, y en la tienda no se puede sin tocar su base. Recomiendo probarlo una vez en un eleventa de pruebas, fuera de la tienda, antes de escribir en la real | Es lo único que falta para confiar en el regreso (auditoría, 2026-11-06) | Del dueño |
| **La caja del navegador en el piloto pierde los tickets al pasar sola al siguiente turno:** ahí no se guardan | En la tienda la caja es la ventana de Windows, que sí los guarda, y el navegador solo abre desde la misma PC (revisión de la rama junta, 2026-11-06) | Pospuesto |
| **A 1024×768 se cortan botones y controles** | El alcance acordado es 1366×768, y a esa medida todo cabe. Se retoma si alguna PC la tiene (auditoría, 2026-11-06) | Pospuesto |
| **Los errores crudos que quedan:** `ConfigurarCaja` (dar de alta y crear la tienda), `PantallaCaja` al arrancar, `Cotizar` al leer el PDF y los respaldos del servicio (`TareasDeFondo`, `RestauracionDeRespaldos`) todavía enseñan el mensaje de Windows | Los ve quien instala o administra, y ahí el motivo ayuda; los de la cajera ya están (auditoría, 2026-11-06) | Pospuesto |
| **Juntar los colores repetidos de `caja.css` en un solo bloque** | Es mantenimiento, y sin ver la pantalla no conviene mover la cascada (auditoría, 2026-11-06) | Pospuesto |
| **Que el agente de Control Print feche con la hora de envío y no suba lo de más de un día** | Lo que ya había salido cuando el agente lo vio por primera vez (se imprimió con la caja cerrada) va con la hora en que entró a la cola: queda en su día en F2, en el desglose y contra el contador. Lo de más de un día no se sube, se quita de la cola como lo mandado y deja una línea en el registro de la caja, sin el nombre del documento (`TrabajoDeLaCola`). Lo que el agente vio en la cola antes de salir va como siempre. El paso de la guía queda de respaldo (auditoría, 2026-11-06) | Hecho 2026-11-09, por revisar |
| **Pasar al «!» lo que hoy avisa por otro lado:** las hojas que faltaron, solo en la caja que imprimió (el aviso ya puede ser de una caja); «Control Print no contesta» y «Cobradas dos veces», y lo del puente con eleventa (su chip), como avisos de su módulo; y los avisos de la tinta, que hoy van a Telegram en pausa | El registro genérico ya está (2026-11-28) y el primero es el papel; mover los demás cambia pantallas que funcionan y sus pruebas, así que se dejó para cuando el dueño vea el «!» en la tienda | Recomendado, sin hacer (2026-11-28) |
| **Decirle a cada PC qué impresora es cada cola sin editar `caja.json`:** que el instalador (o la Configuración de esa caja) pregunte las colas que imprime y el número de su impresora | Lo anotó la revisión de #155 (2026-11-08). El dueño eligió la Configuración (2026-12-09): Configuración › Impresoras e impresiones › «Colas de esta PC», con «Conservar documentos impresos» y la ventana de administrador de Windows si hace falta. El Bloc de notas queda como respaldo en la guía | Hecho 2026-12-09, por revisar |
| **Que la página del instalador diga las colas de `ColasImpresion` cuando la cola elegida es «Ninguna»** | Con «Ninguna» escribe `ColaImpresion: null` y la lista sigue vigilando; «Colas de esta PC» lo enseña tal cual. El instalador del fin de semana no cambia | Recomendado, sin hacer (2026-12-09) |
| **F2 sin nada elegido se deja con otra tecla, y F2 otra vez agrega el lote más nuevo** | Lo propone la auditoría (2026-11-04) para cobrar más rápido; toca las reglas de los paneles de la venta (`PanelesQueSeDejan`). Con la revisión de #155 F2 ya se usa con el teclado (Enter agrega) | Pospuesto |
| **«Cobradas dos veces» hasta «Entendido» o hasta devolver la venta,** como la copia tardía de un trámite | Hoy se ve un mes; quedarse hasta que alguien lo vea pide un campo nuevo (auditoría, 2026-11-04) | Pospuesto |
| **No guardar una lectura de la impresora igual a la anterior** (salvo una por hora) | Son 288 al día con la IP puesta; abrir la Configuración ya no las recorre contra todos los trabajos (revisión de #155), pero la tabla sigue creciendo (auditoría, 2026-11-04) | Pospuesto |
| **Llevar la base por la red en una mudanza** (sin la memoria USB), con un código de un solo uso, y que la clave de Firebird y el código de Control Print viajen con ella | Fue el primer diseño de [la mudanza](#2026-11-11-la-mudanza-de-la-base-dentro-del-instalador): ahorra llevar la memoria y teclear los dos secretos en la PC nueva. Se dejó porque el transporte por la red es lo único que el CI no puede probar, mete estados, rutas y secretos por HTTP en el servicio que vende, y la red de la principal hacia la caja 2 nunca se ha usado en la tienda. Si se retoma, como otra forma de obtener el mismo paquete | Pospuesto (2026-11-11) |
| **Que las demás cajas y los celulares conserven su alta en una mudanza:** mudar `pos.llave`, dar de alta cajas desde el instalador o cambiar la app Android | Hoy solo la caja de la PC de antes conserva su alta; las cajas de otras PC (en la matriz no hay) y los celulares se dan de alta otra vez con el PIN del dueño. Mudar la llave privada la sacaría de su PC, y un alta hecha por el instalador se saltaría el PIN del dueño | Pospuesto (2026-11-11) |
| **Que el instalador pregunte `Eleventa:Cajas` caja por caja fuera de una mudanza** | En una mudanza ya lo escribe solo. En cualquier otro caso (una caja nueva que vaya a vender, cambiar un número) sigue a mano en `servicio.json` | Pospuesto (2026-11-11) |
| **Durante una mudanza, un aviso propio en la franja de la caja** («la base ya está en la otra PC: falta terminar aquí») | Entre sacar la base y terminar, la caja de la PC de antes dice lo de siempre («El servicio de esta PC no contesta: se vende con la copia de esta caja»). Lo que falta lo dicen el instalador y la guía | Pospuesto (2026-11-11) |
| **Corregir `EsPrincipal` de las cajas** | Con los folios sin letra (2026-11-22) la caja de la PC del servicio ya lo lleva (el alta y el arranque). La mudanza sigue sin tocarlo. Hoy solo decide cuál es «la caja principal» para el módulo de impresión (la que lo tiene puesto y, si ninguna, la primera por su serie), no dónde vive el servicio | Pospuesto (2026-11-11) |
| **Que «Traer la base de otra PC» venga elegida también al repetir después de un intento que no la trajo** | Con el programa ya instalado en la PC nueva y la base todavía sin traer, «La base de la tienda» vuelve a la primera opción, que ahí dice «La base de la tienda se queda en esta PC»: siguiendo con «Siguiente» quedaría una caja principal con la base vacía, que al abrirse ofrece crear una tienda nueva. Hoy lo evitan la guía (en la principal, ese día, siempre «Traer…») y la nota de la página, que avisa del paquete. Pediría que la página le pregunte al servicio si su base está vacía, que es lo que se evitó a propósito | Propuesta (2026-11-11), sin hacer |
| **Que una mudanza con el puente apagado también deje escrito `Eleventa:Cajas`** | Si en la PC de antes el puente estaba apagado (como queda después del ensayo), la página de eleventa de la PC nueva viene en «No» y de eleventa no se escribe nada: `Cajas` sigue a mano al prenderlo, y la franja de la caja ya no avisa que no le manda a eleventa (ese aviso sale con `Caja` o `Cajas` escritos). Hoy lo dice la guía | Propuesta (2026-11-11), sin hacer |
| **Techos en el servicio para los plazos del puente** (`Minutos`, `SegundosEntreEnvios`, `SegundosMaximos`, `SegundosAlCobrar` y `DiasDeRespaldos` de `servicio.json`), como los que ya tiene el paquete de mudanza | Hoy el servicio solo les pone piso: uno enorme escrito a mano en `servicio.json` puede detener la lectura de eleventa o la bandeja, o hacer fallar cada cobro (`1e20` segundos no cabe en una espera de .NET). Por la mudanza ya no llega (los topes del paquete, en la PC de antes y en la nueva); solo editando ese archivo, y la guía nunca pide cambiarlos. Tocar las esperas del puente que escribe en eleventa pide probarlo en la tienda (revisión de la mudanza, 2026-11-13) | Pospuesto (2026-11-15) |
| **El instalador «-probado»:** un último trabajo en `prueba.yml`, después de `instalador-en-windows` y `mudanza-en-windows`, que vuelva a subir el mismo `.exe` como `PapeleriaPos-Instalador-1.0.<número>-probado` (solo en una corrida que corrió las pruebas), y que los documentos manden a ese | Hoy el artefacto del instalador se puede bajar en cuanto termina `instalador`, y se queda aunque los otros dos fallen: lo único que lo frena es la regla de la guía (no se da por bueno hasta que pasaron los tres). Cuesta unos minutos y unos 150 MB más de artefactos por corrida a mano (revisión de la mudanza, 2026-11-13) | Pospuesto (2026-11-15) |
| **La prueba de punta a punta de la mudanza también con `conoce=no`:** en la principal se dio de alta otra PC como la caja mudada; «Terminar», con el `traida.txt`, la convierte pidiendo el alta otra vez (`--alta otra-vez`), la caja se da de alta como la misma caja y sube una sola vez lo que cobró con su copia | Esas piezas están probadas por separado (el ayudante, la prueba de identidad), pero no juntas hasta que la caja sube lo suyo. En las tres corridas de la guía no pasa: la caja de la principal no se abre hasta el paso 4 (revisión de la mudanza, 2026-11-13) | Pospuesto (2026-11-15) |
| **Textos de la mudanza que quedan por pulir en casos raros** (revisión de la ronda 2, 2026-11-15): (1) «Cómo quedó» con «ya-estaba» dice «FALTA UN PASO: ve a …» aunque la mudanza haya terminado semanas antes; (2) con «Traer» y la configuración de ese paquete ya escrita aquí, la nota de «La base de la tienda» sigue enseñando el resumen del paquete («El puente llega ESCRIBIENDO en …»); (3) si esta PC tiene las dos notas de un paquete pero su base ya no es esa (se restauró otra), el asistente arma eleventa como una actualización de siempre y «Listo para instalar» puede decir que no se le escribe a eleventa, pero la revisión trae la base y el puente llega como venía en el paquete; (4) con las dos notas y una base vacía, si el `escribir --mudanza` de esa traída falla, la nota `mudanza-configurada.txt` vieja se queda y la corrida siguiente ya no pone la configuración del paquete | Ninguno rompe una regla: `Escribir` solo llega con `escribir --mudanza`, como estaba en el paquete. Son textos que no dicen lo que de verdad queda, en caminos que la guía no toma (después de una mudanza terminada, eligiendo «Traer» a mano, o con la base cambiada después). Arreglarlos pide claves nuevas entre el script y el asistente, o cambiar el contrato | Por revisar (2026-11-15) |
| **«Guardar como mínimos» desde el sugerido** (con «Administrar mínimos»): escribir los mínimos y máximos calculados como propios; y decidir si «Poca existencia» de Productos sigue al interruptor | No se hizo: los dejaría fijos (ya no siguen a la venta) y escribiría en muchas variantes de una vez | Por decidir (2026-11-16) |
| **Lo que quedó fuera de la barra de Productos** (2026-11-20, [propuesta](propuestas/productos.md#recomendaciones-pospuestas)): dejar ver Promociones, Temporadas y Tarjetas a quien tiene «Productos, precios y etiquetas» con autorización (esas vistas ya saben enseñarse solo para consulta); Temporadas y Tarjetas a todo lo ancho; quitar «De eleventa» después de la importación final; las etiquetas de código y las tarjetas en un solo lugar «Para imprimir»; «Tarjeta de precio» desde el detalle; un solo lugar para «Modificar las temporadas»; «Ver el kardex completo» directo a la ficha en su kardex; las vistas de la mudanza con `vn-boton` y `vn-tabla`; probar el acomodo con el encargado en la tienda | El acomodo se hizo sin cambiar permisos ni lo de adentro de la ficha; esto cambia permisos, la ficha o lo que se ve, y conviene verlo primero en la tienda | Pospuesto (2026-11-20) |
| **De la foto del producto desde el celular** (2026-11-26, [paso 12](celular-como-caja.md#paso-12-la-foto-del-producto-2026-11-26)): un permiso «Poner fotos desde el celular» y saber siempre quién la puso (hoy basta la llave del celular y queda a su nombre); un campo que distinga al celular de una PC (hoy es «la caja que nunca ha abierto un turno»); una foto por presentación (la caja de 12 distinta de la pieza); leer HEIC y AVIF en el servicio; una lista de «productos sin foto» en el servicio (hoy sale de la copia) | Lo primero, hasta que el celular no sea solo del dueño; lo demás no hizo falta para el encargo y pide cambiar la base o la copia de las cajas | Para después (2026-11-26) |
| **Ampliar la imagen también en las impresiones:** como la foto del producto en la venta (#213: con el mouse o con Ctrl+Espacio), poder ver en grande la imagen de una impresión, por ejemplo la del trabajo en la cola de Control Print o la de un producto de impresión, sin el mouse | **Hecho en F2 (2026-11-28):** en cada tarjeta (de Control Print y del módulo), el mouse un rato en la miniatura la enseña en grande junto a la tarjeta; Ctrl+Espacio abre el vistazo de la tarjeta del cursor, ↑ ↓ lo pasan a la otra, Espacio la elige sin cerrarlo, Esc o Ctrl+Espacio lo cierran (F2 se queda) y Enter agrega como siempre. Falta, por revisar: la miniatura de «Cotizar» (Ctrl+Q; ya se ve a 110 px) y la línea «Impresiones» del ticket (en la venta, Ctrl+Espacio en ella dice que no tiene foto: juntaría las miniaturas de varios trabajos). Las copias del panel y las tarjetas del contador no tienen imagen | Hecho en F2; lo demás para después (2026-11-28) |
| **Poner el cartucho en la impresora:** el cartucho se compra al proveedor mayorista, así que llega con «Recibir mercancía» (#219) y entra como un producto más, pero **nunca se vende**. Hace falta registrar aparte el momento en que se coloca en la impresora, que es **cuando se acaba el anterior, no cuando llega**: ese día sale del inventario como consumo de la impresora (no como venta ni como merma) y empieza a contar su rendimiento. Por definir: qué impresora y qué tinta, quién puede hacerlo, si se une con los «cambios de cartucho» que ya lee Control Print y con el costo del cartucho de la Configuración de las impresiones | Lo pidió el dueño para otro día (2026-11-27). Hoy el cartucho comprado se quedaría en existencias para siempre, y el costo de la tinta se captura aparte, a mano | Para después (2026-11-27) |
| **Dejar Control Print:** el fin de Control Print está cerca. Lo único que falta es configurar bien los márgenes de las impresiones en el POS (Configuración › costos de las impresiones); con eso el POS ya cubre lo que hacía Control Print | Lo dijo el dueño el 2026-11-27. ~~**Todavía no se ha hecho:** hasta entonces el POS sigue leyendo la cola de Control Print como hoy~~ | **Hecho (dueño, 2026-11-29 y 2026-11-30):** los márgenes y costos de las impresiones ya están configurados y probados en el POS, y Control Print se desinstaló. El servicio de la tienda nunca se configuró con él. No se corre `importar-control-print`: pisaría esa configuración ([impresión](impresion.md#transición)) |
| **El precio especial de las impresiones** (el de Control Print: un margen especial sobre el costo, para ciertos clientes; el cálculo ya está en el módulo, `CostCalculator.SpecialPrice`, sin pantalla) | Se usó 2 veces en 8 semanas en Control Print; el cambio de precio a mano (Ctrl+E en F2, 2026-11-29) cubre el ajuste de cada día ([propuesta](propuestas/cambiar-precio-de-una-impresion.md)). Con nombre escrito no: con los clientes registrados del POS | El dueño (2026-11-29): vuelve cuando se configuren bien los clientes, que el piloto no contempla |
| **Un paquete dentro del departamento de papel, elegido con P en F2** (revisión del PR #258, 2026-11-30) | P supone que el producto es la hoja: su precio de menudeo es por hoja y al cobrar baja una por hoja. Un «Paquete de 500» elegido así se cobraría y descontaría como si fuera una hoja. El catálogo no dice cuántas hojas trae un paquete (solo su presentación), así que no se puede detectar bien sin una regla. Opciones: que los departamentos de papel solo tengan productos por hoja (y el paquete se abra con «Abrir un paquete»), o que P no ofrezca los que no tienen presentación «Hoja» | Por decidir con el dueño |
| **«Cambiar código» en la tarjeta «Central»:** enlazar con un código nuevo sin desenlazar antes (la ruta `/enlace` ya lo acepta), para cambiar la llave de una sucursal | Hoy, para cambiar la llave se desenlaza y se enlaza otra vez, y eso empieza una época nueva y sube todo; con «cambiar código» la época sigue y no se sube nada de más (`central-codigo --reenlazar` en el central solo cambia la llave). Lo propuso la tercera revisión del paso 5 del central ([diseño](propuestas/central-subida-y-cuadre.md#la-tarjeta-central)) | Para después (2026-12-02). Sigue valiendo con el #324: enlazar encima de un enlace se puede, ahora con el PIN y con su aviso |
| **El celular, al volver del segundo plano: si el primer latido falla por la conexión vieja, repetirlo enseguida.** Hoy, al volver de 70 s en segundo plano, el primer latido falla («Software caused connection abort»: la conexión que la app dejó abierta ya no sirve) y la app marca la red como caída hasta el siguiente latido, 30 s después, que abre otra conexión y contesta. La idea, para quien lo tome: al volver al frente, un latido que falla así se repite en ese momento, en vez de esperar al siguiente. Falla, en vez de que OkHttp abra otra conexión por su cuenta, porque `ClienteCaja.clienteBase()` de la app pone `retryOnConnectionFailure(false)`: el arreglo va en el latido (repetir ese GET al volver al frente), no en prender ese reintento para todo, que incluiría los cobros | Medido en el emulador contra un POS de prueba (2026-12-07, al revisar [el PR 47 de `papeleria-pos-android`](https://github.com/Marioalr/papeleria-pos-android/pull/47)): vuelve a contestar a unos 30.7 s por HTTP y a unos 31.8 s por TLS; es el siguiente latido, más el saludo TLS. Pasa igual con la 0.5.12, el código de la publicada (compilada de su etiqueta). Mientras, el menú «Este celular» dice «… · sin conexión» y la pantalla «La conexión», «Sin conexión» (con su causa, si la app ve una, como otra red); la pantalla de venta no cambia y escanear sigue con la copia. Un cobro en ese rato sí pasa (corrido dos veces, una venta cada vez): el envío del cobro no reusa la conexión muerta (OkHttp, con el que habla la app, revisa la conexión antes de un envío que no es una lectura), y si se quedara sin respuesta, la app lo deja «en duda» con su Id y el POS no cobra dos veces el mismo Id (`CobroTest` en la app; `ApiCaja.YaCobradaAsync` y `ContraElPosTest`) | Por hacer (2026-12-07). Es de la app (`Conexion.kt`) y viene de antes de 2G |

## Pendientes

Fase 0:

- [x] Copia de la base de eleventa: `PDVDATA.FDB` (≈ 90 MB), guardada fuera del repositorio
- [x] Revisar el [modelo de datos](modelo-datos.md) propuesto y contestar sus preguntas
- [x] Modelo en código: núcleo, base SQLite y pruebas
- [x] Generador de datos ficticios
- [x] Diagnóstico en Excel sobre los datos ficticios
- [x] Importación de prueba desde eleventa y diagnóstico con los datos reales

Fase 1:

- [x] Impresora de tickets: POS-8360 de 80 mm; formato del ticket de eleventa
- [x] Revisar el [plan de la fase 1](fase-1-caja.md) y contestar sus preguntas (turnos, teclas, fondo, logo)
- [x] Entrega 1: vender y cobrar en una caja (falta probar el cajón cuando lo haya)
- [x] Revisar el [plan de la entrega 2](fase-1-control.md) (control) y contestar sus preguntas
- [x] Entrega 2: control (cancelar, devolver, cambio de precio, transferencias, reglas y bitácora)
- [x] Revisar el [plan de la entrega 3](fase-1-varias-cajas.md) (varias cajas y contingencia) y contestar sus preguntas
- [x] Entrega 3: varias cajas (falta instalarla en la caja principal y probarla con las cajas de la matriz)
- [x] Revisar el [plan de la entrega 4](fase-1-telegram.md) (Telegram) y contestar sus preguntas
- [x] Entrega 4: Telegram (falta crear el bot de verdad y probarlo)
- [x] Revisar el [plan de la entrega 5](fase-1-impresion.md) (módulo de impresión y descuentos) y contestar sus preguntas
- [x] Entrega 5: módulo de impresión, cotizar, la impresora y descuentos (falta probar con la cola de laboratorio)
- [x] Descuentos: en la mercancía, con clientes especiales (entrega 5, parte 3)

Fase 2:

- [x] Revisar el [plan de la fase 2](fase-2-inventario.md) (inventario) y contestar sus preguntas
- [x] Entrega 1: catálogo (F3 Productos) y depuración
- [x] Entrega 2: compras con recepción ciega y el documento del proveedor
- [x] Entrega 3: ajustes, mermas y conteos
- [x] Entrega 4: etiquetas y sugerido de compra

Prueba con una persona real (al cerrar la entrega 2 de la fase 2, [ver arriba](#prueba-con-una-persona-real);
hecha en el PR #31):

- [x] Instalador de prueba de la caja principal (servicio, caja, base ficticia y usuarios), armado en GitHub Actions
- [x] La caja principal se da de alta sola en la prueba
- [x] Guía de prueba dentro de la caja, con las respuestas en un archivo
- [x] Simular lo que no hay: ticket en pantalla, avisos de Telegram en una lista, impresiones de ejemplo
- [x] Franja de prueba y botón para empezar de cero
- [x] Instalarlo y dárselo a quien prueba: la primera prueba fue el 2026-10-10, con la pantalla de hoy
- [ ] La siguiente prueba, con la pantalla nueva lista, el fin de semana del 17 y 18 de octubre (decisión del dueño,
  2026-10-12)

Fase 3:

- [x] Revisar el [plan de la fase 3](fase-3-precios-clientes.md) (precios y clientes) y contestar sus preguntas
- [x] Mayoreo: el F11 de eleventa vende el paquete a su precio; pasa a escalas por cantidad que se aplican solas
  ([decisión](fase-3-precios-clientes.md#decisiones-de-la-revisión))
- [x] Entrega 1: mayoreo y redondeo al peso (el redondeo se quitó el 2026-12-05: el efectivo se cobra exacto)
- [x] Entrega 2: clientes registrados y crédito
- [ ] Entrega 3: consumibles del mes
- [x] Promociones con fechas (2026-10-22): se aplican solas, también sin conexión ([fase 3](fase-3-precios-clientes.md#promociones-y-kits))
- [ ] Kits: pospuestos, la tienda no los usa en eleventa (decidido el 2026-10-22, por revisar)

Piloto en la caja 2 ([ver arriba](#la-versión-unicaja-y-el-piloto-en-la-caja-2)):

- [x] Paso 1: leer eleventa cada pocos minutos (PR #64 y #65; probado en la tienda, solo leyendo, el 2026-10-11)
- [x] Paso 2: cómo escribe eleventa una venta (PR #66; visto en vivo en la tienda, solo leyendo)
- [x] Paso 3: mandar cada venta con la bandeja de salida (PR #67 y #69), en código; todavía no se escribe en el eleventa
  real
- [x] Paso 4: cancelaciones, devoluciones, turno, corte y entradas y salidas (PR #70, #72 y #73), en código
- [x] Los riesgos verificados el 2026-10-12: el cobro espera el último escaneo y «Pagó con» no toma escaneos como
  dinero; solo efectivo en la caja 2; la lectura de eleventa respeta lo que sigue en la bandeja (PR #82, #83 y #85)
- [x] Paso 6, la entrega 10: la base contra apagones (PR #84); el servicio de la caja 2 la respalda cada día
- [x] Paso 6, lo que falta: cómo se actualiza la caja 2 del piloto con un arreglo, sin perder su base ni la
  configuración del puente (2026-10-21: `servicio.json` en ProgramData y `actualizar.ps1` con respaldo y vuelta atrás, que
  prueba en Windows el flujo «Instalación»; falta usarlo en la tienda,
  [cómo](pruebas-en-tienda.md#actualizar-la-caja-2-del-piloto))
- [x] Eleventa abierto en la caja 2 en el mismo turno (adoptar su turno y tomar su corte) y los folios repetidos
  (2026-10-16, en código; falta probarlo contra la copia en el paso 5)
  ([diseño](migracion-eleventa.md#lo-que-falta-para-el-piloto-diseño-2026-10-12-por-aprobar))
- [x] Devoluciones y cancelaciones de ida y vuelta con eleventa (2026-10-16, en código; falta ver en vivo la de otra
  caja o de otro turno, que mientras se devuelve en eleventa, y probarlo contra la copia en el paso 5)
- [x] Los respaldos de eleventa: detectar una restauración y el respaldo propio con `gbak` (2026-10-17, en código; falta
  ver en la tienda dónde está `gbak.exe` en la caja 2 y probarlo contra la copia en el paso 5)
- [ ] Antes de vender en la caja 2: revisar en F3 › «De eleventa» el «Mayoreo de eleventa por revisar». El F11 de eleventa (el segundo precio que
  el cajero pone a mano) no existe en la caja nueva: lo que no tenga escala se cobra a menudeo
  ([paridad](paridad-eleventa.md#venta-y-cobro))
- [ ] En la tienda, mirar lo que la [paridad con eleventa](paridad-eleventa.md#qué-mirar-en-la-tienda) marca «por
  confirmar»
- [ ] Paso 5: semanas de prueba contra una copia servida por un Firebird 2.0.1 como el de la tienda
- [ ] Paso 7: el fin de semana del 17 y 18 de octubre
  ([guía](pruebas-en-tienda.md#fin-de-semana-del-17-y-18-de-octubre))
- [ ] La primera escritura en el eleventa real, con el visto bueno del dueño
- [ ] Paso 8: enseñar a quien atiende la caja 2
- [x] Terminar el puente con eleventa (dueño, 2026-12-04): cinco PR en 2E, antes del central — **fusionados en `main`** (#413, #414, `d7e79348`, #434, #437), más el cuadre del puente (#427)
  ([qué es](#2026-12-04-terminar-el-puente-con-eleventa))
- [x] El modo multicaja con el puente (decisión del dueño, 2026-10-12, para al aprobar el piloto; el 2026-11-09 lo adelantó): en
  código, cada caja del POS con su caja y su turno de eleventa; falta instalarlo en la caja principal
  ([guía](pruebas-en-tienda.md#el-piloto-con-el-servicio-en-la-caja-principal)). Desde el 2026-11-11 la base se muda con el
  instalador ([la mudanza](#2026-11-11-la-mudanza-de-la-base-dentro-del-instalador)); falta hacerlo en la tienda

Pedidos del dueño para otro día (2026-11-07, al probar la caja 2):

- [x] **Buscar dentro de una familia desplegada:** con el submenú abierto, como los colores de las pinturas, escribir para
  seguir buscando ahí mismo. Por ejemplo, «az» deja el azul. Es aparte del cuadro de búsqueda de arriba. **Hecho (2026-11-08):**
  al desplegarla, el cuadro guarda lo buscado y se queda con la cantidad; lo escrito filtra sus valores; Esc o ← regresan lo
  buscado. Lo del lector entra por su código.
- [x] **Elegir varios del submenú:**
  - Ctrl+Enter en un producto lo aparta sin cerrar el menú, para elegir otro color o el producto de abajo (el de junto a
    los lapiceros, por ejemplo);
  - cada uno apartado lleva un globito con su número, para saber cuáles van;
  - Supr quita el último apartado;
  - Enter sin Ctrl, o una tecla rápida, los agrega todos al ticket.

  **Hecho (2026-11-08).** El dueño: Enter agrega solo los apartados (lo que tiene el cursor no entra si no se apartó), y
  Ctrl+clic aparta, como Ctrl+Enter.

  **A prueba (2026-12-10, el dueño: «implementalo y despues de testearlo por unos dias decido cual es mejor»).** Con la
  familia desplegada, Ctrl+Enter también borra lo escrito para buscar el siguiente, y si se escribió algo más que la
  cantidad después del último Ctrl+Enter, Enter agrega también el que tiene el cursor (una vez, si ya estaba apartado):
  «ver», Ctrl+Enter, «blan» y Enter agregan el verde y el blanco. Sin escribir nada después (o solo la cantidad, o
  moviéndose con las flechas), y fuera de una familia, Enter sigue agregando solo los apartados. El dueño decide después de
  unos días si esto se queda o regresa la regla del 2026-11-08.
- [x] **La caja no se cierra desde arriba:** ni con la barra de la ventana ni con el menú de arriba; desde ahí solo se
  minimiza. Se cierra desde el corte, como en eleventa. **Hecho (2026-11-08):** la × y Alt+F4 la minimizan, el menú del
  usuario decía «Minimizar la caja» y el corte trae «Cerrar la caja». Desde el 2026-11-21 (ya sin el menú del nombre) minimiza el
  botón «–» junto a «Salir de …» (también en «¿Quién atiende?» y al abrir el turno), Ctrl+Shift+M y «Minimizar la caja» arriba de
  «Salir». En el navegador, como antes.
- [x] **Quitar el margen de arriba de la ventana,** como en eleventa: ver si se puede. **Hecho (2026-11-08):** era la barra
  de título de Windows (el dueño). Ya no está.

Decidido al hacerlo (2026-11-08), por revisar:

| Tema | Decisión | Dónde |
|---|---|---|
| Un clic sin Ctrl con apartados | Aparta ese también y agrega todos: no se pierde ninguno | `PantallaVenta.razor` |
| Esc con apartados | Los quita y lo dice («Se quitaron los 2 apartados»). Con la familia desplegada, Esc primero la cierra | `PantallaVenta.razor` |
| Lo apartado y lo que lee el lector | El código entra al ticket como siempre y lo apartado se queda, con su tira, hasta Enter o Esc | `PantallaVenta.razor` |
| La ventana sin barra de título | Ocupa el área de trabajo de Windows (la pantalla menos la barra de tareas), no la pantalla completa: eleventa y lo demás se siguen abriendo desde la barra de tareas. Sin barra no se mueve ni se cambia de tamaño | `VentanaDeWindows.cs` |
| Cerrar la caja en el corte | Siempre a la vista en el corte, también con el turno abierto (lo dice debajo). Pasa por lo que ya preguntaba al cerrar: lo que falta imprimir y el corte en eleventa | `PantallaVenta.razor`, `MainWindow.xaml.cs` |

Piloto con dos cajas ([ver arriba](#para-el-piloto-con-dos-cajas)):

- [ ] Primer fin de semana en la tienda: conocer la red, las impresoras, los grabadores y el equipo; solo mirar y
  anotar, salvo los grabadores y, si el dueño lo aprueba, el script y el registro Dhcp-Client
  ([guía](pruebas-en-tienda.md#primer-fin-de-semana-conocer-la-tienda))
- [ ] Script de diagnóstico de red, probado antes en una PC con Windows, corriendo en las dos cajas si el dueño lo
  aprueba, con su ícono para el personal en la caja 2 y la instrucción ([qué registra](notas.md#red-de-la-tienda))
- [ ] Segundo fin de semana, si el dueño lo aprueba: arreglar la red
  ([guía](pruebas-en-tienda.md#segundo-fin-de-semana-arreglar-la-red))
- [x] En el POS, por la red: la caja 2 vuelve a buscar a la principal, avisos de nombres o WSD, la franja de «sin
  internet» y la bitácora de red (en código, 2026-10-17; falta verlo en Windows y en la tienda)
- [ ] Las tres impresoras de inyección en el módulo de impresión (en código desde el 2026-11-03; falta la L5590 en la tienda)
- [x] Impresora de tickets compartida: reintento y botón «Reintentar» (la cola de la caja, entrega 5, parte 3), en
  código; falta probarla en la tienda con las dos cajas
- [ ] Corregir Telegram para que cumpla «solo el dueño»: rechazar el vínculo desde un grupo y revisar quién aprieta el
  botón (hoy se autoriza por chat; [notas](notas.md#reportes))
- [x] Reportes de ventas por periodo contra el año anterior: se adelantaron (2026-10-22, por revisar) y la parte 1 de la
  entrega 9 ya está ([avance](#primero-la-versión-unicaja-entrega-0))
- [x] Exportar los reportes de ventas y del inventario a Excel, guardar archivos desde la caja y «Ventas por período»
  (entrega 9, parte 2, 2026-10-22; falta verlo en Windows)
- [ ] Después de la prueba con una persona real y su aprobación: el reporte de la ganancia real del mes y el punto de
  equilibrio
- [ ] Capturar cada gasto cuando se paga (propuesta, por aprobar: con la entrega 3 de la fase 3)
- [ ] Probar en Windows con las dos cajas reales: servicio, alta de la caja 2, contingencia, respaldos, ventana de la
  caja y ticket desde las dos (el cajón, cuando lo haya)
- [ ] Medir un día pico (~120 tickets) con las dos cajas, en la caja principal real, con el simulador de cajas (ya está,
  2026-10-17: `scripts\simular-dia-pico.cmd`, [guía](pruebas-en-tienda.md#el-día-pico-en-la-caja-principal-real))
- [x] Departamentos en el POS: darlos de alta, cambiarles el nombre y desactivarlos (#104, 2026-10-17: Productos ›
  Departamentos, `RegistroDepartamentos.cs`); desde el 2026-11-07, en el piloto los manda el POS, y desde el #177 también se
  crean desde la ficha del producto ([paridad](paridad-eleventa.md#productos-y-precios))
- [x] La importación final sin las ventas que ya mandó el puente (por `VENTATICKETS.ID` y su marca), para no contarlas
  dos veces en los reportes (2026-10-17, en código: `importar-eleventa --base`, se puede repetir y dice qué hizo;
  [cómo](migracion-eleventa.md#la-importación-final)). Lo que no se decide solo (una venta de la caja 2 anotada a mano en
  eleventa, una devolución que no llegó a uno de los dos lados) queda en una lista para revisarlo a mano
- [ ] Antes del piloto: respaldo cifrado en ~~Backblaze B2~~ Google Drive (dueño, 2026-12-03, D8; falta ver si a mano o automático), con una restauración de ensayo, y vigilancia de la caja
  principal en Healthchecks.io ([notas](notas.md#respaldo-fuera-de-la-tienda-y-aviso-de-apertura)). **No se hizo:** el piloto
  empezó sin él y hoy los respaldos del POS están en el mismo disco que su base (auditoría 2, A12-04)
- [ ] Soporte a distancia para instalar las actualizaciones (NetBird gratis u otro, [notas](notas.md#cuentas-y-pagos))
- [ ] Ya, sin costo: configurar los grabadores de las dos sucursales por seguridad
  ([lista](camaras.md#configurar-el-grabador))
- [x] Correr las pruebas en cada PR, en Windows y en Linux, y arreglar las 8 que fallaban en Linux
  ([notas](notas.md#código-y-pruebas))
- [ ] Escribir el plan de la fase 4 (primero, servicios con costo real) y revisarlo con el dueño

Varias sucursales ([pospuesto](#varias-sucursales-pospuesto)):

- [x] Retomar la [propuesta del central](servidor-remoto.md) (Oracle Cloud Always Free PAYG): el dueño la retomó el
  2026-11-30 y contestó sus preguntas; entrega 6.1, cuadre `6a`–`6f`, simulador (#425), panel `P1a`–`P5` y scripts ARM64 `P6` / paso 8 (#439 `4ef59b99`) ya en `main`; falta despliegue/medición física en la VM y paso 9 (encenderlo)
- [ ] Revisar con el dueño el [diseño de la entrega 6.1](propuestas/central-subida-y-cuadre.md) (subida y cuadre), sin
  programar todavía
- [ ] Cerrar la [evaluación del bot de Telegram](evaluacion-telegram.md) para una fase posterior (fuera de la 1.ª fase del
  servidor)

Depuración del inventario (antes del piloto, [ver arriba](#depuración-del-inventario)):

- [ ] Dar de baja los productos que ya no existen
- [ ] Sacar del inventario el equipo de la tienda (impresoras, engargoladoras, enmicadoras, mobiliario) y registrarlo como [inversión](#administración-y-punto-de-equilibrio)
- [ ] Juntar los productos capturados dos veces (los que marca el diagnóstico)
- [ ] Corregir unidades: los productos a granel que eleventa tiene en KG (listón, micas, hojas sueltas…)
- [ ] Pasar a servicios lo que eleventa vende como producto a granel (impresiones, copias, engargolado, enmicado,
  escaneo)
- [ ] Marcar las recargas y los pagos de servicios como cobro a terceros, antes de comparar contra el año anterior
  (falta esa decisión en la depuración y la opción en la ficha; tampoco existe todavía la decisión «es equipo»)
- [ ] ~~Conteo físico completo: reemplaza todas las existencias de eleventa~~ **Sin día D** (dueño, 2026-11-28): se cuenta
  por partes, con el conteo cíclico ([catálogo único](propuestas/central-catalogo-unico.md#5-las-existencias-no-necesitan-día-d))
- [ ] La depuración y el conteo de la temporada vacacional, en un solo recorrido por zonas
  ([2026-12-09](#2026-12-09-la-temporada-vacacional-en-la-matriz-depuración-conteo-fotos-y-temporada))
- [ ] Revisar los productos con el mismo nombre: pueden ser el mismo dado de alta dos veces o productos distintos, y
  varios tienen precio distinto (la lista, con los datos reales, está fuera del repositorio: es la de la depuración de
  nombres del 2026-11-27)
- [ ] Para que las familias de la búsqueda salgan completas (análisis de los nombres, 2026-10-11):
  - corregir los errores de dedo (la lista está en el mismo archivo);
  - escribir el surtido de una sola forma (hoy hay más de diez) y las medidas igual («1.0 mm», «250 ml», «#9», «C/12»);
  - llenar la marca de cada producto, con una sola escritura;
  - pasar «pieza o paquete» y «por metro» del nombre a presentaciones y mayoreo.

Por definir:

- [ ] Una red aparte para los celulares de los empleados: «no hace falta por ahora pero es algo que se debe cubrir» (dueño,
  2026-12-03; [seguridad en la red](#decisiones-vigentes))
- [x] Corte Z de la caja 2 durante el piloto: se hace en eleventa y la caja nueva toma ese corte; antes de que eleventa lo
  haga, al intentar el corte o al salir, la caja nueva avisa que el corte se hace en eleventa (2026-10-12; la caja ya
  toma ese corte desde el 2026-10-16,
  [diseño](migracion-eleventa.md#lo-que-falta-para-el-piloto-diseño-2026-10-12-por-aprobar))
- [x] Revisar la [propuesta de rediseño de la interfaz](propuesta-interfaz.md) con su prototipo: aprobada el 2026-10-10
- [x] Las preguntas de la venta para la entrega 0 (2026-10-10): rápidos Copia B/N ($2) y CURP ($10, 10 impresiones);
  sin billetes rápidos (se escribe lo que dio); sin sonidos por ahora
- [x] Para el piloto en la caja 2 (2026-10-10): las altas y los cambios de precio se siguen haciendo en eleventa, y el
  ticket de la caja 2 lleva el folio de eleventa ([piloto](#la-versión-unicaja-y-el-piloto-en-la-caja-2))
- [ ] Contestar las demás [preguntas de la propuesta](propuesta-interfaz.md#preguntas-para-el-dueño) antes de cada
  entrega: antes de la 1, las de los permisos (el corte del turno, el PIN tras unos minutos); antes de la 4, bandeja o
  tarjeta para las impresiones
- [ ] Probar el lector en la tienda: qué manda con los códigos de 11 cifras y su ritmo al teclear. En la caja 2 está como
  puerto COM: leer sus ajustes en eleventa, ponerlos en «Lector» de `caja.json` y ver si eleventa se queda con el puerto
  mientras está abierto ([guía](pruebas-en-tienda.md#el-lector-de-la-caja-2-por-puerto-com-piloto-alfa))
- [ ] Instalador de la tienda para el administrador: servicio, cajas, firewall, carpeta de la caja con permisos y las
  colas de las impresoras de inyección ([detalle](#instalación-y-usuarios-de-windows)). Hoy son los scripts de
  `instalacion/`, y para actualizar, `actualizar.ps1` (2026-10-21)
- [ ] Si eleventa se restaura a un respaldo durante el piloto: lo que la caja 2 le había mandado y se perdió allá, ¿se
  anota a mano en eleventa (así quedó, por revisar en la pantalla de la caja 2) o la caja 2 lo vuelve a mandar sola, con
  folios nuevos? ([respaldos](migracion-eleventa.md#lo-que-falta-para-el-piloto-diseño-2026-10-12-por-aprobar))
- [ ] La importación final no quita ni aplica nada por adivinar: una venta de la caja 2 que se anotó a mano en eleventa
  (allá no lleva la marca), o una devolución que no llegó a uno de los dos lados, queda en una lista para revisarla a mano
  (2026-10-17). ¿Hace falta poder quitar a mano del historial el ticket de eleventa de una venta así?
  ([importación final](migracion-eleventa.md#la-importación-final))

- [ ] Si la sucursal 2 abre antes de la fase 7: guardar la lista de gastos de apertura con comprobantes
- [ ] Administración: insumos del mes (papel térmico, cinta, limpieza…) para la ganancia mensual
  ([detalle](#administración-y-punto-de-equilibrio)); el dueño lo pasó a la fase 3 al revisar la fase 2 (es la
  [entrega 3](fase-3-precios-clientes.md#3-consumibles-del-mes), «Consumibles del mes»). Propuesta, por aprobar: que
  esa entrega capture todos los gastos del mes cuando se pagan (renta, luz, insumos, sueldos y lo demás); el reporte de
  la ganancia, después de la prueba con una persona real
- [ ] Módulo de convivencia: el POS nuevo como una caja más de eleventa. Decidido el 2026-10-10: es el piloto en la
  caja 2 ([convivencia](migracion-eleventa.md#el-piloto-convivencia-con-eleventa))
- [ ] Exportar la base a una versión de eleventa (pedido por el dueño el 2026-10-11), como opción aparte: la base nueva
  no se adapta a eleventa
- [ ] Demás funciones a la medida (las describe el dueño)
- [x] Privilegios de los clientes registrados: descuento, mayoreo, crédito, pedido sin anticipo y apartar sin pagar;
  nada más ([decisión](fase-3-precios-clientes.md#decisiones-de-la-revisión))
- [ ] Regla para pedidos de no registrados: monto máximo que se prepara sin anticipo, y días para borrar el celular
- [x] Reportes que usa el dueño: ventas por día, mes y año a la fecha, y contra el año anterior; se agregarán más
  ([para el piloto](#para-el-piloto-con-dos-cajas))
- [x] Recargas y pago de servicios: pospuestos ([idea](ideas.md#recargas-y-pago-de-servicios))
- [x] Apartados y cotizaciones: el eleventa de la tienda no los tiene
- [x] Impresoras de la matriz, todas por red: una de tickets para las dos cajas, dos WF-6590 y una L5590
- [x] La utilidad y la ganancia solo las ve el dueño (2026-10-09)
- [x] Con los reportes: ¿contra el mismo día de la semana del año pasado o contra la misma fecha? Hoy y la semana, contra
  el mismo día de la semana (52 semanas antes); el mes y el año, contra las mismas fechas (decidido el 2026-10-22, por
  revisar)
- [x] Gastos del mes (2026-10-09): renta, luz, insumos y sueldos; todo lo que se gaste se captura en el momento para
  saber al cierre cuánto se ganó ([administración](#administración-y-punto-de-equilibrio))
- [x] «La primera prueba» después de la que se retoman los reportes es la prueba con una persona real (2026-10-09)
- [ ] Con los reportes, después de la prueba con una persona real: ¿el sueldo del dueño es gasto? ¿Qué terminal de
  tarjeta y qué comisión? ¿Un faltante de corte lo absorbe el negocio o el cajero?
- [ ] Equipo y luz: no hay fecha de compra (2026-10-09). Propuesta, por aprobar: depreciarlo desde el arranque. Falta la
  lista del equipo con lo que vale hoy y los años de uso que le quedan (las tres impresoras de inyección, la de tickets,
  engargoladora, enmicadora, guillotina, PC); el recibo de CFE y la marca y modelo de cada equipo se anotan el primer
  fin de semana
- [x] Impresoras y cajón (2026-10-09): lo de las impresoras ya estaba dicho ([notas](notas.md#impresoras)); no hay
  cajón (ya se sabía). Qué cola tiene cada PC, para qué se usa cada impresora y cuánto se cobra en cada una se anotan
  el primer fin de semana, con el personal y en Control Print
- [x] Red (2026-10-09): todo por cable salvo la caja 2 (Wi-Fi), y ya hay un switch; el internet se fue 3 veces en el
  último medio año y suele tardar unas 12 horas en volver; no hay ningún no-break; el problema ya pasaba con el módem
  solo y con otro módem, y solo pasa en una caída real (desconectar el módem no lo reproduce). Los modelos del módem y
  del Tenda se anotan el primer fin de semana
- [x] Red, para el diagnóstico (2026-10-09): se cae toda la red local, no solo la caja 2; pasa casi siempre que se va
  el internet; antes del Tenda esperaban a que volviera, usaban los datos del celular y conectaban la impresora directo
  a la PC con un cable de red
- [x] Sin lista de compras (2026-10-09): el arreglo de la red se hace con lo que ya hay
- [x] Red (2026-10-09): cuando pasa, la red local se cae en cuanto se va el internet y vuelve en cuanto regresa
  ([notas](notas.md#red-de-la-tienda))
- [ ] ¿Se deja el script de diagnóstico corriendo en las dos cajas desde el primer fin de semana, y se activa el
  registro Dhcp-Client de Windows? El script solo lee y arranca desde un acceso directo, sin cambiar la configuración
  de Windows; el registro guarda lo que pasa con las direcciones en la próxima caída
- [ ] Durante el piloto, las recargas y los pagos de servicios: ¿se registran a mano en el POS como cobro a terceros
  para que el corte cuadre, si su efectivo entra al mismo cajón?
- [ ] Mientras la sucursal 2 use eleventa: ¿le manda mercancía la matriz? Si sí, se registra en el POS como salida con
  motivo «A sucursal 2», al costo promedio, hasta que existan los traspasos
- [ ] Autorizar por Telegram: hoy basta con tener el chat vinculado. ¿Se pide además un PIN antes del piloto (el bot lo
  pide, lo borra y la caja principal lo verifica; no necesita el central) o un monto máximo para aprobar así?
- [x] Fiscal: hoy no se factura nada; de eleventa solo se usa el punto de venta (ni pulso ni facturación)
- [x] Contador (2026-10-09): no hay por ahora (está en los planes); mientras, el IVA de la luz y de las compras es costo
  ([idea](ideas.md#otras-ideas-que-han-salido))
- [ ] WhatsApp: ver [pendientes](whatsapp.md#pendientes)
- [ ] Dispositivos propios: ver [ideas](ideas.md)
- [x] «Servicios» con la CURP, `/servicios` y `/curp` en el buscador (2026-10-31, [trámites](tramites.md#la-curp-en-la-caja-2026-10-31))
- [ ] La CURP en la caja 2, un fin de semana, con la CURP del dueño ([guía](pruebas-en-tienda.md#la-curp-en-la-caja-2)); y el aviso
  de privacidad en el mostrador ([decisión 9](tramites.md#decisiones-para-el-dueño))
