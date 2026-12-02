# Auditoría 2: una sucursal, de punta a punta (solicitud)

> **Solicitud, sin ejecutar** (2026-11-30; afinada el 2026-12-02). Este documento dice qué se audita, con qué reglas y
> cómo se entrega. La auditoría todavía no se corre y no se toca código.
>
> **Numeración.** Es la segunda del repositorio. La **auditoría 1** es «la auditoría antes de cerrar el piloto»
> (2026-11-03 a 2026-11-07, PR #156): sus decisiones están en [el plan](../plan.md#2026-11-04-la-auditoría-antes-de-cerrar-el-piloto)
> y lo que dejó pospuesto, en la tabla de recomendaciones del mismo plan. No tenía número; desde esta se numeran.
>
> **Cuándo se corre.** Cuando esté en `main` la parte que completa el puente: que el POS mande en el catálogo y lo
> escriba en eleventa ([catálogo único](../propuestas/central-catalogo-unico.md), pasos A1 a A4). Se audita ese `main`,
> y el informe dice sobre qué commit se hizo, de este repositorio y del de la app.
>
> **El commit, precisado (2026-12-02).** A1 a A4 ya están en `main`, pero el interruptor del catálogo no se puede encender
> mientras falte recibir mercancía en el POS: se audita el `main` que ya traiga recibir mercancía (R2, PR #305), el PR que
> quita «Falta recibir mercancía (R2)» y los servicios con su producto (PR #310), para que los tres estados del alcance se
> puedan encender en una instancia de prueba. El paso 5 del central queda fuera si no está fusionado para entonces.
>
> **Lo que no depende del commit empieza antes** (cuando el dueño lo ordene): el escaneo de datos reales en la historia, la
> revisión de documentos y el borrador de la hoja de reglas vigentes (ola 0), el inventario de funciones de eleventa 5
> (área 11 a), y del área 5 la revisión independiente del código de la app y lo que se corre en el emulador.
>
> **Si `main` avanza durante la auditoría:** la ola 0 anota los PR abiertos en ese momento (para que un hallazgo diga «en
> curso en #N» en vez de repetirlo) y la ola 3 revisa cada hallazgo crítico o alto contra el `main` más reciente («sigue
> vigente en …» o «ya no aplica desde …»). La auditoría no detiene las fusiones.

## Alcance

- **Una sola sucursal a la vez.** Vale igual para la matriz y para la sucursal 2. **No** se evalúa el modo servidor ni
  la lógica de varias sucursales: quedan fuera el modo central, la bandeja de subida, la identidad de la instalación,
  la réplica y los diseños de [`servidor-remoto.md`](../servidor-remoto.md) y de `docs/propuestas/central-*.md`. Si
  ese código rompe algo de una sucursal con todo lo del central **apagado**, eso sí es hallazgo.
- **Topología.** Una sucursal trabaja con **1 o 2 cajas en PC más 1 o 2 celulares** con la app (Kotlin). Una sucursal
  de 1 PC debe poder pasar a 2 PC **en cualquier momento, sin fricción ni fallos de concurrencia**.
- **Con eleventa y sin él.** Hoy la tienda convive con eleventa por el puente y lo irá dejando poco a poco, sin día de
  corte. Se audita la sucursal en los tres estados: eleventa manda, el POS manda en el catálogo, y sin eleventa.
- **Los dos repositorios:** este (`Marioalr/papeleria-pos`: servicio, caja de Windows, interfaz, instalación, puente e
  impresiones) y el de la app (`Marioalr/papeleria-pos-android`).

## Reglas de ejecución

- **Solo lectura.** La auditoría no modifica código, no abre PR con arreglos y no cambia ninguna configuración ni edita
  los documentos viejos del repositorio. Los arreglos son otra etapa, que el dueño autoriza después de leer el informe.
- **Nada se da por hecho sin abrir el archivo.** Cada hallazgo cita archivo y línea del commit auditado y marca su nivel
  de evidencia con una de tres etiquetas:
  - **`comprobado-ejecución`:** se corrió una prueba, el simulador, `adb`, una consulta o una medición real.
  - **`comprobado-código`:** se trazó la ruta completa en el código fuente (archivo y línea), sin ejecutarla.
  - **`inferencia / por comprobar en tienda`:** un comportamiento que solo se supone o que no se puede ver desde
    desarrollo; no entra como hallazgo confirmado, entra como pregunta o al guion de la parte B.
- **Revisar decisiones ya tomadas antes de abrir un hallazgo.** Antes de marcar algo como bug, el agente comprueba en
  [el plan](../plan.md) y en la hoja de reglas vigentes de la ola 0 si ese comportamiento fue una decisión expresa del
  dueño (por ejemplo, que F1 no pregunte al salir de una ficha con cambios o que no haya tope de cambio en F12). Si
  contradice una decisión vigente pero igual implica riesgo, no se reporta como bug: va aparte como **«Decisión vigente
  a reconsiderar»** con su evidencia.
- **Lo que solo se ve en Windows se dice así.** La ventana de la caja, el foco real del WebView y los periféricos
  reales (impresora de tickets, cajón de dinero, lector de códigos) no se pueden ver desde la máquina de desarrollo: lo
  que no se pudo ver va al guion de «por comprobar en la tienda», priorizado y con tiempo estimado, para que el dueño lo
  mire un fin de semana.
- **El emulador primero, el celular después.** Lo que no depende del aparato (el ciclo de vida, que Android mate el
  proceso, dos celulares a la vez, una app vieja contra un servicio nuevo, el contrato con la caja) se corre en el
  emulador de la PC de desarrollo y se etiqueta `comprobado-ejecución (emulador)`. Al celular real le queda la cámara, el
  uso con una mano, la velocidad real y la red de la tienda.
- **El celular sí se ve desde la máquina de desarrollo.** Ahí mismo se corrió la suite de pruebas de la app, con el
  celular conectado. El agente que audita la app **pide expresamente** al dueño lo que necesita en cada momento
  («conecta el celular», «desbloquéalo», «acepta la depuración», «abre la app») y espera a que esté hecho; no da nada
  por visto si no lo pidió y lo vio. Nunca desinstala la app ni borra sus datos.
- **Sin la tienda.** No hay conexión a ningún equipo de la tienda ni a sus bases. Se trabaja con la base ficticia, el
  simulador de cajas (`simular-cajas`) y, para el puente, copias locales de eleventa (nunca la de referencia).
- **Sin datos reales.** Al repositorio y al informe no entran códigos de producto, importes de ventas, contadores,
  series, direcciones ni nombres reales. Ningún PIN, llave ni clave en archivos, comandos o registros.
- **Medir, no opinar, donde se pueda.** Rendimiento y memoria llevan número, cómo se midió y en qué máquina. En la PC de
  desarrollo otras sesiones corren suites al mismo tiempo: las mediciones del área 4 toman el candado de las suites
  (`~/.cache/tpv-tools/suite.lock`) mientras miden, usan núcleos que las suites no usan y anotan qué más corría. Las
  suites se corren como las corre el CI; una prueba inestable se reporta, no se reintenta hasta que pase.
- **Las reglas del proyecto son parte del criterio:** todo con teclado; F12 confirma el cobro, sin tope de cambio ni
  segundo Enter; los permisos de Administración son solo Puede o No; primero lo que eleventa ya hace; arreglos con el
  equipo que ya hay, sin listas de compras.
- **Windows de verdad sin ir a la tienda.** Las pruebas de Windows del CI (`windows`, `instalador-en-windows`,
  `mudanza-en-windows`) se pueden correr a mano (`workflow_dispatch`) sobre el commit auditado, y se permiten **ramas
  desechables** solo para correr sondeos en esos runners: sin PR, sin fusionar y borradas al terminar. Lo que se vea ahí
  es `comprobado-ejecución (Windows del CI)` y sale de la parte B.
- **Cuidar el gasto.** La auditoría 1 se cortó la primera vez por lanzar demasiados buscadores a esfuerzo máximo. Esta va
  en olas, con pocos agentes por lote y verificación de cada hallazgo crítico o alto antes de darlo por bueno.

### Cómo la corren los agentes

Para que varios agentes no se pisen, no repitan trabajo ni pierdan avance si se corta una sesión, la parte A se ejecuta
en **cuatro olas** en este orden:

1. **Ola 0 — Preparación y verificación de documentos (1 agente, una sola vez).**
   - Fija los commits exactos de ambos repositorios, corre las suites de pruebas como el CI (anotando tiempos y pruebas
     inestables) y ejecuta un escaneo automatizado por patrones para buscar secretos o datos reales en archivos e
     historia de git (sin leer commits a mano).
   - **El escaneo cubre más que las ramas:** también las referencias de los PR en GitHub (`refs/pull/*/head`) de los dos
     repositorios, porque un PR fusionado «aplastado» conserva ahí sus commits originales (casos conocidos: PR #283, #288
     y #295, a los que se les quitaron datos reales antes de fusionar, y las versiones reescritas de #303 y #304); y los
     cuerpos y comentarios de los PR (`gh api`). Además de los patrones, usa como diccionario los códigos, nombres y
     direcciones reales de las copias locales de eleventa, **sin imprimirlos nunca** (solo dónde aparecen). No hace falta
     descargar un escáner: basta `git grep` sobre todos los commits. Quitar una referencia de PR de GitHub solo lo hace su
     soporte, a petición: el informe lo dice si hace falta.
   - **La hoja de reglas vigentes empieza llena** con las decisiones que el dueño ya dio (el plan y sus «Decidido»: cobro
     sin topes, todo con teclado, permisos Puede/No, pocas reglas por producto, servicios registrados con su producto, la
     ficha de F2 según «Ver costos», el interruptor del catálogo y su riesgo, existencia negativa al recibir «por
     revisar»…), y la compuerta solo pregunta lo que de verdad queda en duda.
   - Revisa los documentos en alcance (dejando fuera los del modo central/servidor) buscando **contradicciones entre
     documentos y choques claros entre lo documentado y el código real**. Ignora narrativa histórica ya sustituida; solo
     atiende reglas que afectan cómo opera hoy una sucursal.
   - **Compuerta de aclaración con el dueño (una sola ronda):** entrega una lista corta, numerada y directa con las
     contradicciones reales donde no queda claro qué debe mandar («el doc A dice X, el doc B dice Y y el código hace Z:
     ¿cuál es la regla vigente?»). Con las respuestas del dueño arma una **hoja temporal de reglas vigentes** (fuera del
     repositorio) que los agentes de la ola 2 usan como fuente única de verdad. Los documentos viejos o contradictorios
     no se editan aquí: se anotan en el informe para actualizarlos después.
2. **Ola 1 — Área 10 en aislamiento total (1 agente en blanco).**
   - Puede correr en paralelo con la ola 0 o mientras el dueño contesta las preguntas, porque ese agente **no lee**
     código, documentos, la hoja de reglas vigentes ni ningún resultado de otras áreas.
   - **El orquestador le deja la instancia lista** (`preparar-prueba`, carpeta y puerto propios, un usuario cajero de
     prueba) y le pasa solo la dirección y ese usuario. En el navegador usa **solo** capturas, el texto visible, clics y
     teclas; no el árbol de accesibilidad, el DOM ni JavaScript (el árbol de accesibilidad enseña los `aria-label`).
3. **Ola 2 — Áreas técnicas en lotes chicos (2 a 3 áreas a la vez).**
   - Cada agente recibe el resumen de la ola 0, la hoja de reglas vigentes confirmada por el dueño y el alcance de su
     área. Las áreas extensas (**3, 9, 11 y 13**) se dividen en **dos sub-alcances explícitos** para no saturar el
     contexto.
   - Cada área guarda su borrador parcial en disco (en un directorio temporal fuera del repositorio) para que, si se
     corta la sesión o se agota la cuota, la auditoría se pueda reanudar sin repetir lo ya terminado.
4. **Ola 3 — Verificación adversaria y consolidación (orquestador + 1 verificador).**
   - **Verificación adversaria en todas las áreas:** cada hallazgo **crítico o alto** pasa por un agente distinto al que
     lo encontró, cuyo encargo es **intentar refutarlo** (buscar defensas en capas superiores, comprobar la ruta
     completa de llamada o reproducirlo). Si no se sostiene con evidencia, baja a inferencia o se descarta.
   - **IDs estables y deduplicación:** cada hallazgo lleva un ID fijo por área (`A1-01`, `A3-01`, `A12-01`…) que se
     conserva en los PR de arreglo y en la revisión final. Si el mismo problema sale en dos áreas, se consolida bajo un
     solo ID canónico y se referencia desde la otra para no contarlo dos veces.
   - **Plantilla corta y control de ruido:** cada hallazgo sigue una ficha breve y uniforme (ID, gravedad, nivel de
     evidencia, archivo y línea, reproducción o ruta de disparo, impacto real, arreglo y tamaño). Los hallazgos **bajos
     o cosméticos** se agrupan por pantalla o módulo para no diluir lo importante.

**Aislamiento y limpieza al correr pruebas:** toda prueba dinámica (suites, `simular-cajas`, instancia para el área 10,
puente contra copia de eleventa) usa su propia carpeta temporal y puerto propio, nunca compartiendo base ni puerto entre
dos agentes a la vez. Antes de abrir el PR del informe, se comprueba `git status` limpio (solo
`docs/auditorias/auditoria-2-informe.md`), sin dumps, bases temporales ni capturas rastreadas.

## Dónde se corre y con qué

En dos partes, porque cada lugar ve cosas que el otro no:

| | Parte A: en la PC de desarrollo | Parte B: en la sucursal 2, un fin de semana |
|---|---|---|
| Qué es | Casi toda la auditoría: verificación de docs, leer el código de los dos repositorios, correr las suites, el simulador de cajas, el puente contra copias de eleventa y el recorrido del cajero nuevo | Lo que solo se ve en Windows, con el equipo, los periféricos y la red de verdad |
| Áreas | **3, 4, 5, 6, 7, 8, 9, 11, 12 y 13 completas** (la 5, con el celular conectado a esta PC; la 11, contra copias locales de eleventa; la 12, probando scripts y restauración en entorno aislado); **10** en navegador contra el servicio local (sin cuadros nativos de Windows); de la **1 y la 2**, lo que se deduce del código | **1 y 2** (foco y postura con mouse y teclado, Word, WhatsApp y periféricos reales: impresora de tickets, cajón y lector), los tiempos y la memoria en esa PC, de la **5** lo que depende del Wi-Fi de la tienda (alcance y reconexión al caminar), de la **10** los pasos que tocan cuadros nativos de Windows, y de la **12** la instalación/actualización real en Windows |
| Por qué ahí | Están los dos repositorios, las suites, el Firebird de prueba, las copias y las herramientas de Android con las que ya se probó la app en el celular; se puede forzar la concurrencia con muchas cajas simuladas y repetirla; no toca la tienda | Esa PC tiene eleventa, los periféricos y el POS como se usan: es donde se nota un foco perdido, un atajo que no llega, un ticket atorado o una espera que en desarrollo no existe |
| Quién | Los agentes en 4 olas; el dueño responde la compuerta de la ola 0 y conecta/desbloquea el celular cuando el agente del área 5 se lo pide | El dueño con una sesión de Claude en esa PC, siguiendo el guion priorizado y con tiempo estimado que sale de la parte A |

**Excepción del dueño (2026-12-02): la parte B, el jueves 3 de diciembre.** Por única vez se puede ejecutar entre semana
en la PC de la sucursal 2, con el dueño presente y con las mismas reglas de producción de abajo. Como la parte A todavía
no habrá terminado, ese día se sigue una guía general escrita de antemano (fuera del repositorio:
`Documents/TPV/auditoria-2-parte-b-jueves.md`) con lo que de todos modos solo se ve ahí; lo que la parte A encuentre
después y necesite la tienda va a un fin de semana posterior.

**El celular.** El dueño lo puede conectar a la PC de desarrollo unas horas (fuera de la red de la tienda) o el jueves a
la PC de la sucursal 2, en la red de la tienda. En la PC de desarrollo se hace lo del área 5 que no depende de la red de
la tienda; en la sucursal 2, el alcance del Wi-Fi y la reconexión al caminar.

**La parte B no es correr la auditoría en la caja.** Es producción: no se instala nada sin aprobación, no se corre nada
pesado con la tienda abierta, y todo lo que escribe (el simulador, las ventas de prueba) va a **una base de prueba
aparte**, con el puente apagado en esa instancia. Nunca contra la base real ni contra el eleventa real.

**Listas de control obligatorias para la parte B (antes y después):**

- **Antes de empezar:** confirmar que la instancia de prueba usa carpeta de datos y puerto propios, que el puente real
  está apagado o completamente aislado de esa instancia, y si las pruebas de impresión de tickets usan la impresora real
  con papel de prueba o una cola ficticia.
- **Al terminar el fin de semana:** detener la instancia de prueba, apartar o limpiar sus archivos temporales, dejar el
  servicio real arriba y el puente en su estado normal, y comprobar con una verificación rápida que la caja queda lista
  para abrir el lunes sin sorpresas.

**La versión.** Se audita un commit de `main` (el que ya tenga los pasos A1 a A4 del catálogo) y en la sucursal 2 se
instala **el instalador y las herramientas armados de ese mismo commit**, para que lo que se vea en pantalla sea el
código que se leyó. El informe anota el commit y los números de versión. La app del celular, igual: la de la cabeza
auditada de su repositorio.

**La segunda caja.** No hace falta para la auditoría: las carreras entre cajas (folios repetidos, bloqueos, el
inventario) se buscan mejor en desarrollo, con varias cajas simuladas a la vez contra el servicio real, que con dos
personas tecleando. Lo único que una segunda PC de verdad agrega es **ver el paso de 1 a 2 PC** en la red de la tienda
(dar de alta la segunda caja, que encuentre a la principal, su letra y sus folios). Para eso basta llevar un fin de
semana una laptop con Windows como caja 2 temporal; es opcional. El celular se audita en desarrollo (área 5); en la
tienda solo se mira cómo se porta con su Wi-Fi.

**Lo que hace falta en la PC de la sucursal 2 para la parte B:**

- El instalador y el paquete de herramientas del commit auditado (trae `simular-cajas`, `preparar-prueba` y
  `observar-eleventa`).
- Una base de prueba en esa PC (`preparar-prueba`), para medir y vender de mentiras sin tocar la real.
- Lo que ya trae Windows: el Administrador de tareas y el Monitor de rendimiento (memoria, manejadores y objetos GDI
  del servicio, de la caja y de su WebView), y la grabación de pantalla (`Win+Alt+R`) para que quien audita vea dónde
  quedó el foco.
- Del SDK de .NET que ya tiene: `dotnet-counters` y `dotnet-dump`, para la memoria del servicio tras un día de trabajo.
- De las herramientas de Android que ya tiene: `adb logcat`, para ver qué hace la app al perder y recuperar la red de
  la tienda. Lo demás de la app (bloquear, cambiar de app, que Android mate el proceso) ya se vio en desarrollo.
- Word, WhatsApp de escritorio, la impresora de tickets, el cajón de dinero y el lector, que ya están: son el flujo que
  se observa.
- El celular con la app de la versión auditada, en el Wi-Fi de la tienda.

Esa PC conserva de cuando se desarrolló en ella (dueño, 2026-11-30): Claude, el SDK de .NET, las herramientas de
Android y una copia del repositorio, muy atrasada. Así que la parte B la puede llevar ahí mismo una sesión de Claude, un
fin de semana y con el dueño presente, en vez de una lista de pasos a mano. Antes de empezar: poner el repositorio en el
commit auditado (sin compilar ni instalar desde él: se instala el instalador de ese commit) y trabajar solo contra la
base de prueba. Lo que salga (mediciones, grabaciones, lo que diga `observar-eleventa`) se queda fuera del repositorio.
No hace falta acceso remoto a esa PC.

## Áreas a auditar

### 1. Experiencia de uso, foco y flujo de trabajo (escritorio)

- **Operación 100 % con teclado, sin perder el cursor.** El POS se opera completo sin mouse. Con `Tab` y las demás
  teclas, el orden es lógico y predecible, y el indicador de foco es inequívoco: se sabe al instante dónde está el
  cursor sin buscarlo. Pantalla por pantalla y cuadro por cuadro: venta, F2, cobro, corte, Productos (F3), Inventario
  (F4), Clientes, Reportes, Configuración y Administración; qué pasa con el foco al abrir y al cerrar cada panel, tras
  un error, tras un aviso y tras un cuadro nativo de Windows (guardar, imprimir, el del driver).
- **Transición híbrida: mano derecha en el mouse, izquierda en el teclado.** El mouse se usa al intercalar con lo de
  fuera: trámites del estado, Word y WhatsApp (contestar, copiar imágenes, enviar o imprimir archivos recibidos). Al
  terminar de imprimir o copiar, el operador queda con la derecha en el mouse y la izquierda en el teclado.
- **Entrar y salir del POS en esa postura.** Contando lo que ya resuelven las herramientas de `Ctrl+Alt+H`: si al
  volver con un clic o con un atajo de mano izquierda el foco cae directo donde se necesita, sin clics de más ni
  estados muertos (la ventana al frente pero sin recibir teclas, un panel abierto que se traga el primer Enter, el
  foco en el fondo de la página). Qué atajos se alcanzan con la izquierda sola y cuáles obligan a soltar el mouse.
- **Periféricos reales en el flujo de caja:** respuesta del **lector de códigos de barras** ante dos escaneos seguidos
  rápidos, con un modal abierto o cuando el foco se fue a otro lado; y fluidez al cobrar con `F12` frente a la
  **impresora de tickets** (apagada, sin papel o lenta) y la apertura del **cajón de dinero**.

Dónde mirar: `src/PapeleriaPos.Interfaz/wwwroot/caja.js` y `caja.css`, `Componentes/PantallaVenta.razor`,
`DecodificadorLector.cs`, `EntregaDelLector.cs`, `src/PapeleriaPos.Caja/` (`MainWindow.xaml.cs`,
`PanelDeHerramientas.cs`, `ImpresoraWindows.cs` y las herramientas), `src/PapeleriaPos.Impresion/ColaDeImpresion.cs` y
[`caja-y-control.md`](../caja-y-control.md).

### 2. Experiencia visual en horas pico

En hora pico se copian varias imágenes, se imprimen varios documentos y se agregan varios productos en poco tiempo.

- Si de un vistazo se sabe: **qué ya entró al ticket, qué documentos ya se imprimieron y cuáles faltan.**
- Si la pantalla **previene cobros dobles y artículos faltantes** al alternar rápido entre Word o WhatsApp y el POS:
  una impresión cobrada dos veces, una que nunca se cobró, un producto escaneado que no entró, un ticket en espera
  olvidado, dos tickets abiertos del mismo cliente.
- Jerarquía y densidad a 1366×768: qué compite por la atención, qué aviso tapa a otro, qué estado solo se nota por un
  color o por un texto chico.

Dónde mirar: la venta y F2 (`ImpresionesPorCobrar.razor`), los chips y avisos de la franja, los tickets en espera, y
[`pruebas-en-tienda.md`](../pruebas-en-tienda.md).

### 3. Bugs, fallos, integridad de datos y fugas de memoria

*(Por tamaño, en la ola 2 conviene dividir esta área en dos sub-alcances: (a) estabilidad, fugas, periféricos y huecos
de pruebas; (b) integridad ante fallos, contingencia sin conexión y concurrencia local).*

- **Causas de caídas, congelamientos y cierres inesperados,** y fugas de memoria o de recursos: hilos, temporizadores,
  conexiones, manejadores de archivo, suscripciones de eventos, circuitos de Blazor, memoria gráfica del WebView,
  imágenes y PDF en memoria. En el servicio, en la caja de Windows y en la página del celular.
- **Integridad ante fallos y periféricos:** que no se pierda un ticket en curso con un cierre abrupto o un corte de luz
  (caja y servicio), que registrar la venta y descontar el inventario sea atómico (o todo o nada, también con el puente
  y con las impresiones dentro de la venta), y que una **impresora de tickets apagada, sin papel o trabada** ni un fallo
  del cajón al dar `F12` congelen la caja, pierdan la venta o provoquen un cobro doble.
- **Reconciliación sin conexión (escenario concreto):** simular una caída de red entre la caja 2 o el celular y la
  principal durante varias ventas (incluyendo productos dados de baja, promociones, impresiones y cambio de turno) y
  auditar exactamente qué pasa al reconectar: folios, existencias, ventas duplicadas o rechazadas y avisos al cajero.
- **Concurrencia local que escala (de 1 a 2 o más PC, más la app, a la vez):** bloqueos de la base, folios de ticket
  repetidos, carreras en el inventario y en el cobro de una misma impresión, y los conflictos al **sumar una segunda PC
  a una sucursal que trabajaba con una sola** (alta de la caja, letra y folios, turnos, la copia local, contingencia,
  la «única caja»). Y el camino de regreso: quitar una PC.
- **Mapa breve de huecos en pruebas automatizadas:** qué flujos críticos de dinero, inventario, permisos, contingencia o
  puente hoy no tienen cobertura automatizada (dónde se depende solo de pruebas manuales).

Dónde mirar: `RegistroCaja.cs`, `ApiCaja.cs`, `ApiContingencia.cs`, `AlmacenLocal.cs`, `Contingencia.cs`,
`CopiaDeLaCaja.cs`, `ApiCajas.cs`, `BaseContraApagones.cs`, `ImpresoraWindows.cs`,
`src/PapeleriaPos.Impresion/ColaDeImpresion.cs`, el puente (`src/PapeleriaPos.Eleventa/`, `EnvioVentasEleventa.cs`) y el
simulador (`src/PapeleriaPos.Herramientas/Simulador/`). Revisar también lo que la auditoría 1 dejó **pospuesto** en el
plan.

### 4. Optimización y rendimiento

- Cuellos de botella que se puedan quitar para ahorrar recursos y acelerar lo que se repite en hora pico: consultas (las
  que traen de más, las que se repiten por petición, índices que faltan), algoritmos, scripts de la página, lo que se
  vuelve a pintar sin necesidad y los procesos de fondo (lectura de eleventa, respaldos, vigilancia de impresoras,
  avisos). Con las metas que ya existen: escanear en menos de 100 ms, buscar en menos de 300 ms, cobrar en menos de
  500 ms, y el servicio en menos de 300 MB sin crecer de un día a otro. Cada propuesta, con lo que se gana y lo que
  cuesta.
- **Degradación a 6–12 meses en el POS propio:** no medir solo con la base ficticia chica. Simular el volumen de un año
  de operación (ventas, movimientos de kardex, bitácora, impresiones y respaldos) y medir tiempos de búsqueda, reportes,
  corte del día y crecimiento de SQLite y archivos en disco.

### 5. La app en Kotlin

En sus dos papeles reales:

1. **Caja adicional en hora pico.** Con las PC ocupadas, alguien de total confianza cobra en el celular: velocidad y
   estabilidad.
2. **Movilidad en la tienda.** Conteos de inventario a distancia y escaneo rápido de productos grandes, estorbosos o
   lejos de la caja, sin llevarlos al mostrador: sacar el celular de la bolsa, escanear y listo.

Y además: estabilidad en la red local y reconexión; el ciclo de vida (sacarla del bolsillo, bloquear y desbloquear,
cambiar de app, que Android mate el proceso) **sin perder el carrito ni el conteo**; la ergonomía para usarla aprisa
con una mano; qué pasa con dos celulares a la vez, y con el celular y una PC sobre el mismo ticket o el mismo producto;
y **compatibilidad de versiones** cuando se actualiza el servicio en la PC pero un celular sigue en una versión anterior
(si avisa con claridad o falla en silencio).

**Quién la audita.** Se divide en dos papeles para evitar ceguera de taller (que no solo se revisen falsos positivos,
sino también lo que el autor pudo pasar por alto):

- **Operación y pruebas en el celular:** la sesión que desarrolló la app, porque ya tiene armado cómo compilar,
  instalar y probar en el celular desde la PC de desarrollo y sabe qué pedirle al dueño. Aporta evidencias
  (`comprobado-ejecución`, logs, capturas) sin arreglar nada.
- **Revisión independiente de código:** un agente distinto que no escribió la app revisa directamente su código de ciclo
  de vida, concurrencia, contrato de API, almacenamiento de llaves y red, además de la verificación adversaria de la ola
  3 sobre todos los hallazgos críticos y altos.

Dónde mirar: el repositorio de la app (`app/`, `pos/`, `escaner/`, `nucleo/` y su `docs/`) y, de este lado,
`ApiCobroDelCelular.cs`, `ApiConteosDelCelular.cs`, `SesionesCelular.cs` y [`celular-como-caja.md`](../celular-como-caja.md).

### 6. Seguridad y privacidad (preparación para el modo servidor)

Es el único punto que mira hacia el modo servidor, **sin evaluar lo ya hecho para el servidor**.

- Vulnerabilidades que ya están en el código de una sucursal, escritorio y app, y que **dañarían al servidor o se
  podrían explotar al conectarse a internet:** inyección (SQL, comandos, HTML en la página, rutas de archivo),
  validación de entradas, manejo de secretos y credenciales, deserialización, permisos locales de archivos y del
  servicio, tráfico sin cifrar, lo que pasa sin llave desde la misma PC, sesiones y llaves de cajas y celulares,
  archivos que llegan de fuera (PDF, imágenes, Excel, CFDI, el archivo de traspaso), y dependencias con fallos conocidos.
- **Privacidad de clientes en trámites, impresiones y diagnósticos:** la tienda maneja actas, CURP, constancias y
  recibos de clientes. Comprobar que ningún archivo temporal de trámite quede huérfano tras un cierre abrupto o reinicio
  de Windows, y que ningún nombre de documento, CURP ni dato personal de clientes se fugue a registros del servicio,
  mensajes de Telegram, miniaturas retenidas más allá de su plazo o paquetes de soporte (`juntar-datos-piloto`).
- **Sin el factor humano:** lo que haga el cajero se cubrirá después en los manuales. Aquí solo la defensa técnica.
- **Datos reales en el repositorio.** La regla es que nunca entran ([plan](../plan.md)): ni códigos o nombres de productos,
  importes, contadores, folios, series, direcciones, nombres de personas o de equipos, ni precios, costos o márgenes de la
  tienda. Revisar que se cumple en los dos repositorios, **también en su historia** (commits viejos, no solo los archivos de
  hoy), en las pruebas, los documentos, los ejemplos y las descripciones de los PR, usando el escaneo automatizado por
  patrones de la ola 0 (sin revisar commits a mano). Lo que se encuentre se reporta con el tipo y la propuesta para
  quitarlo (del archivo, y de la historia si hace falta), **sin copiar nunca el dato al informe**; si aparece una
  credencial o dato sensible y el repositorio se llegara a compartir o abrir, no se publica el hash del commit exacto en
  un PR antes de purgarlo. Ya pasó más de una vez que algo así llegó a subirse a una rama; no se ha revisado si algo
  quedó en la historia.

Dónde mirar: `SeguridadCajas.cs`, `LlaveDelServicio.cs`, `ApiCajas.cs`, `IntentosPorAparato.cs`, `TramiteEnCurso.cs`,
`ArchivosDeTramites.cs`, `JuntarDatosDelPiloto.cs`, `ApiTelegram.cs`, los scripts de `instalacion/`, y en la app, dónde
guarda su llave y cómo habla con la caja principal.

### 7. Propuestas de funciones nuevas

**Entre 5 y 10, no más,** de alto impacto, que agilicen el flujo descrito en las áreas 1 y 2 **sin desviar ni retrasar
el paso a varias sucursales.** Cada una con: qué problema quita, a quién le ahorra qué, cuánto trabajo es (chico,
mediano o grande) y qué toca del código. Ordenadas por impacto.

### 8. Módulo de impresiones y costeo real

- **Integridad de los trabajos:** que un documento mandado a imprimir **no pueda perderse ni duplicarse** en ninguna
  circunstancia, y que el estado de cada trabajo refleje siempre lo que pasó físicamente (salió, salió a medias, no
  salió, se cobró, no se vendió), con la impresora apagada, sin papel, con la PC reiniciada o con dos PC imprimiendo a
  la vez.
- **Cálculo y cotizaciones realistas:** que las fórmulas de costo y de cotización sean precisas y reflejen el costo
  real de operar (tinta por color, papel, mantenimiento, luz, depreciación, margen, mínimo y redondeo).
- **Trazabilidad de consumibles y desgaste,** sin saltos ni pérdida de datos:
  - cambios de cartucho o de tinta y de caja de mantenimiento;
  - cambios de precio de los consumibles **sin corromper lo histórico**;
  - variaciones del rendimiento real por el desgaste del equipo;
  - el costo y el consumo de las limpiezas de cabezales, periódicas o extraordinarias.

Dónde mirar: `src/Impresiones/` (`Medicion/CostCalculator.cs`, `Datos/TarjetasDelContador.cs`, las lecturas de la
impresora), `ImpresionesPorCobrar.razor`, `ConfiguracionImpresora.razor` e [`impresion.md`](../impresion.md).

### 9. Permisos, inmutabilidad y control contra la merma

*(Por tamaño, en la ola 2 conviene dividir esta área en dos sub-alcances: (a) permisos, roles e inmutabilidad; (b)
vectores de merma / cuadre del corte y propuesta de productos por metro).*

- **Cumplimiento estricto, sin atajos:** que ningún permiso configurado se pueda saltar, ni por la pantalla, ni por un
  atajo de teclado, ni llamando directo al servicio, ni en la base. Acción por acción de `AccionControlada`.
- **Diseño de roles y autonomía:** permisos que faltan, que sobran o que están mal agrupados, con ajustes para que el
  día fluya **sin pedirle al dueño a cada rato.**
- **Inmutabilidad de cortes y reportes:** que un corte de caja o un reporte ya emitido no se pueda alterar ni borrar, o
  que toda corrección deje un rastro que tampoco se pueda borrar.
- **Robo hormiga:** qué controles técnicos da hoy el POS y cuáles faltan para prevenir la merma o notar de inmediato
  una diferencia de inventario, pensados para trabajar junto con los manuales y procedimientos que vendrán.
- **Que el corte cuadre sin que falte dinero a escondidas.** Ponerse en el lugar de un cajero que quiere quedarse con
  efectivo sin que el corte, los reportes ni el inventario lo delaten, y recorrer cada camino que el POS le deja: cobrar
  sin registrar la venta; borrar o dejar morir un ticket en espera ya cobrado; cancelar o devolver después de cobrar;
  bajar un precio a mano o dar un descuento y cobrar el precio completo; registrar menos piezas de las entregadas;
  marcar una impresión como «no vendida», como servicio o con otro precio; copias e impresiones que salen de la
  impresora y nadie cobra; lo que se escribe a mano por monto (la línea de impresiones, el artículo común); entradas,
  salidas y retiros de efectivo; abrir el cajón sin venta; cambiar la forma de pago; el corte a ciegas y sus
  diferencias; lo que se hace sin conexión o desde el celular; y lo que se cobra en eleventa mientras conviven. De cada
  camino: si hoy se puede, con qué permiso, **qué rastro deja y quién lo vería y cuándo** (el corte, un aviso, un
  reporte que nadie abre, nada), y qué control barato lo cerraría o lo haría visible en el corte del día. Es defensa
  técnica: lo que toque a los procedimientos se anota para los manuales.
- **Propuesta para lo que se vende por metro:** un diseño práctico dentro del POS para auditar y controlar el
  inventario de productos por metro (son varios y no es viable medirlos en cada conteo): formas ágiles de verificar y
  de notar faltantes.

Dónde mirar: `src/PapeleriaPos.Nucleo/Control/Permisos.cs`, `ServicioControl.cs`, la bitácora (`ConsultaBitacora.razor`),
`CorteCaja.razor`, `HistorialCortes.razor`, `RegistroCorteDelDia.cs`, los conteos (`ConteoDelDia`, `ConteoCompleto`,
los del celular) y [`inventario.md`](../inventario.md).

### 10. El cajero recién contratado (curva de aprendizaje)

Qué pasa el primer día de un cajero nuevo, que nunca vio el POS ni eleventa.

- **Quien lo revisa no conoce el sistema ni hace trampa técnica.** Lo hace un agente aparte en la ola 1, que empieza de
  cero: no lee el código, los documentos del repositorio, la hoja de reglas vigentes ni los demás hallazgos antes de
  usarlo. Adopta el perfil de alguien con uso básico de Windows y WhatsApp que nunca ha operado un TPV, y se guía **solo
  por lo visible en pantalla** (texto visible y capturas), **sin inspeccionar el DOM ni leer `id`, `aria-label` o clases
  CSS** para adivinar qué hace un botón. Solo tiene la aplicación corriendo en el navegador contra el servicio local
  (en la parte A), con permisos de cajero y datos inventados; lo que dependa de cuadros nativos de Windows se anota
  para observarlo en la parte B. Cuando se atore, primero anota dónde y por qué, y solo después puede consultar la ayuda
  que tendría un cajero (la de la propia pantalla y los manuales para cajeros, si existen).
- **Si es fácil de aprender.** Recorre lo que le toca a un cajero, en el orden de un día: abrir el turno, vender (por
  código, por nombre, a granel, artículo común), cobrar con cada forma de pago, dar cambio, dejar y retomar un ticket en
  espera, cancelar y devolver, cobrar impresiones y copias (F2, IMP, el rápido de copias), entradas y salidas de
  efectivo, consultar un precio o una existencia, atender un aviso, y el corte. De cada tarea: si la encontró sin que
  nadie le dijera, cuántos intentos le tomó, qué lo confundió (una palabra, una tecla, un aviso, un estado que no se
  nota) y si supo que la había terminado bien.
- **Qué conocimientos mínimos pide.** Lo que hay que saber antes de sentarse: leer y escribir, el teclado (las teclas
  de función, `Tab`, `Esc`, `Alt`), nociones de Windows, de dinero y de cambio, palabras del oficio o del propio POS que
  nadie nacido fuera de la tienda entendería. Y lo que hay que memorizar porque la pantalla no lo dice: qué atajos no
  están a la vista, qué solo se sabe porque alguien lo contó.
- **Si logrará usar todo lo que le toca, o si algo le costará siempre.** Separar tres cosas: lo que se aprende en la
  primera hora, lo que toma unos días de práctica, y lo que seguirá costando aunque pase el tiempo porque es raro,
  tiene muchos pasos, depende de recordar algo o castiga el error (lo que se hace una vez al mes, lo que solo pasa
  cuando algo falla: la impresora atascada, la caja sin red, un cobro que no pasó). De esto último, qué lo haría fácil:
  un texto en la pantalla, un nombre más claro, menos pasos, o una hoja de ayuda junto a la caja.
- **El error del novato.** Qué equivocaciones comete alguien nuevo sin darse cuenta (cobrar de menos, un ticket
  olvidado, una impresión sin cobrar, cerrar algo sin guardar), si la pantalla se lo avisa y si puede deshacerlo solo
  o necesita al dueño.
- **Lo mismo, en corto, para el celular,** con lo que le toca a quien cobra o cuenta inventario con él.

Esta área se revisa **antes** de que ese agente conozca el resto de la auditoría: una vez que alguien sabe cómo
funciona, ya no puede verlo como nuevo. Sus notas van tal cual, en el orden en que se topó con cada cosa.

### 11. El puente con eleventa, por si la convivencia se alarga

*(Por tamaño, en la ola 2 conviene dividir esta área en dos sub-alcances: (a) inventario de funciones de eleventa 5,
uso real y qué conviene agregar al puente; (b) degradación a meses vista, paridad, cambios externos e interruptores).*

La tienda deja eleventa poco a poco y **no hay fecha definitiva de cierre: puede alargarse meses.** Mientras tanto el
puente es lo que mantiene iguales a los dos programas, así que se audita aparte y pensando en que dure.

**Se empieza por investigar eleventa 5,** antes de abrir el código del puente:

- **El inventario de sus funciones.** Todo lo que eleventa 5 hace, módulo por módulo (ventas y cobro, formas de pago,
  crédito y clientes, productos, departamentos, kits y paquetes, promociones y mayoreo, inventario, recibir mercancía,
  ajustes, kardex, compras y proveedores, cortes y turnos, entradas y salidas de efectivo, cajeros y sus permisos,
  reportes, facturación, respaldos, varias cajas, y lo que traiga que aquí no se haya visto). Las fuentes, en este
  orden: la ayuda y los manuales oficiales de eleventa **consultados ese día** (anotando la dirección y la fecha, y la
  versión y edición que tiene la tienda), la estructura de una copia local de su base (tablas, columnas, disparadores y
  generadores, que dicen qué guarda cada función), y lo ya observado con `observar-eleventa`.
- **Cuáles usa la tienda.** De cada función, si la tienda la usa de verdad, por lo que se ve en la copia (si sus tablas
  tienen movimiento y de cuándo) y por lo que el dueño ya dijo en los documentos. El informe pone la fecha de cada copia
  usada: lo que se diga del uso real vale hasta esa fecha. Sin traer cifras: basta «se usa a
  diario», «se usó alguna vez», «nunca». Lo que no se pueda saber así va a la lista de preguntas para el dueño.
- **Qué pasa hoy con cada una mientras conviven.** Una tabla, función por función: si el POS ya la hace; si el puente
  la lleva de eleventa al POS, del POS a eleventa, en los dos sentidos o en ninguno; y **qué pasa hoy si alguien la hace
  en eleventa** (o en el POS) con los dos abiertos: llega al otro lado, se pierde, se duplica, o los deja distintos sin
  que nadie lo note. En los tres estados del alcance: eleventa manda, el POS manda en el catálogo, y sin eleventa.
- **Cuáles conviene agregar al puente.** Con esa tabla, la lista corta de lo que vale la pena llevar por el puente si la
  convivencia se alarga, ordenada por lo que evita (dinero o existencias que no cuadran, trabajo doble del cajero, algo
  que hoy obliga a seguir abriendo eleventa). Cada una con: en qué sentido viaja, qué tablas de eleventa toca, cuánto
  trabajo es (chico, mediano o grande), su riesgo, y **qué habría que observar antes en la tienda** con
  `observar-eleventa`. Y al revés: lo que **no** conviene agregar, porque sale más barato dejar de hacerlo en eleventa.
  Sigue la regla del proyecto: primero lo que eleventa ya hace.

**Después, el puente que ya existe, visto a meses de uso:**

- **Que no se degrade con el tiempo:** lo que crece sin tope (la bandeja de salida, lo «por revisar», los mapeos, los
  avisos, el kardex que se relee), los tiempos de la lectura y de cada envío con el historial de un año, y lo que se
  acumula si nadie atiende lo «por revisar» durante semanas.
- **Que los dos sigan iguales:** cada camino por el que el POS y eleventa pueden quedar distintos sin aviso
  (existencias, costos, precios, ventas, cortes, turnos), cómo se notaría y cómo se repara. Si hace falta una
  comparación periódica de punta a punta que diga «están iguales» o qué difiere.
- **Lo que cambia por fuera:** una actualización de eleventa que cambie su base, un respaldo restaurado en eleventa o en
  el POS, eleventa cerrado o su servidor apagado por días, el reloj de la PC mal puesto, una caja nueva o una que se
  quita, y que alguien edite a mano algo en eleventa que el POS cree suyo.
- **Los interruptores:** cada opción que decide quién manda (escribir, los conteos, el catálogo, recibir mercancía),
  qué pasa al prender y al apagar cada una con cosas pendientes, en qué orden se pueden prender, y que el camino de
  regreso a «solo eleventa» siga abierto en cualquier momento sin perder nada.
- **El día en que se deje eleventa:** qué queda dependiendo de él (folios, turnos, mapeos, la huella de la base) y qué
  habría que hacer ese día. No se diseña el cierre; se anota lo que hoy lo estorbaría.

Con las reglas de siempre para eleventa: solo copias locales, nunca la de referencia ni la de la tienda; nada de
restaurarlas con `gbak` 2.5; la clave de Firebird nunca en archivos, comandos ni registros; y ningún dato real al
repositorio ni al informe.

Dónde mirar: `src/PapeleriaPos.Eleventa/`, `EnvioVentasEleventa.cs`, `LecturaEleventa.cs`, `ApiPuenteEleventa.cs`,
`PuenteEleventa.razor`, [`migracion-eleventa.md`](../migracion-eleventa.md),
[el catálogo único](../propuestas/central-catalogo-unico.md) y
[recibir mercancía](../propuestas/recibir-mercancia-con-eleventa.md).

### 12. Instalación, actualizaciones, respaldos y recuperación

Un respaldo que nunca se restauró ni una actualización que deja parada la caja en sábado no sirven en producción.

- **Respaldos y restauración de verdad:** comprobar que los respaldos automáticos se generan, pasan su revisión de
  integridad real y que `restaurar.ps1` y el flujo de restauración del servicio efectivamente levantan una sucursal
  completa (en entorno de prueba) sin corromper datos ni perder ventas recientes. Revisar qué pasa si el disco está casi
  lleno o si la PC se apaga a media restauración.
- **Actualizaciones a prueba de fallos:** revisar `papeleria-pos.iss`, `instalar-pc.ps1`, `instalar-servicio.ps1` y
  `actualizar.ps1` frente a fallos a la mitad (caja abierta, servicio trabado, migración de base que falla, corte de
  luz) y confirmar que la vuelta atrás deja la tienda operable y dice con claridad qué pasó.
- **Desfase de versiones entre equipos:** qué ocurre si se actualiza el servicio en la PC principal pero la caja 2 o un
  celular siguen en una versión anterior (si el POS avisa claramente qué actualizar o si falla en silencio o corrompe
  datos).
- **Rotación, disco y soporte en sitio:** comprobar que registros, respaldos, copias de actualización y archivos
  temporales de impresiones no llenan el disco tras meses de uso, y si los avisos y archivos de diagnóstico alcanzan
  para entender un fallo en la tienda sin herramientas de desarrollo.

Dónde mirar: `instalacion/` (`papeleria-pos.iss`, `instalar-pc.ps1`, `instalar-servicio.ps1`, `actualizar.ps1`,
`restaurar.ps1`), `src/PapeleriaPos.Instalacion/`, `Respaldos.cs`, `RestauracionDeRespaldos.cs`,
`RestaurarRespaldo.razor`, `TareasDeFondo.cs`, `BaseContraApagones.cs` e [`instalacion.md`](../instalacion.md).

### 13. Exactitud financiera, trastienda y cuadre de reportes

*(Por tamaño, en la ola 2 conviene dividir esta área en dos sub-alcances: (a) crédito, transferencias y promociones /
mayoreo; (b) compras, facturas CFDI, kardex y cuadre entre reportes y cortes).*

Flujos con impacto directo en dinero, costos e inventario que ocurren fuera del escaneo rápido de mostrador:

- **Crédito de clientes, abonos y transferencias:** saldos, abonos parciales, liquidaciones, abonos rechazados, crédito
  registrado sin conexión y verificación de transferencias; comprobar que ningún movimiento se duplique ni descuadre el
  saldo del cliente ni el corte del día.
- **Compras, recepción con factura CFDI y kardex:** lectura de CFDI y notas PDF, alta/actualización de existencias y
  cálculo de costo promedio; verificar que una compra, una devolución o un ajuste no distorsionen costos, márgenes ni el
  valor del inventario durante los meses siguientes.
- **Promociones, escalas de mayoreo, temporadas y abrir paquetes:** redondeos, IVA, descuentos combinados, devolución
  parcial de ventas que llevaron promoción y conversión entre paquete y pieza.
- **Cuadre de punta a punta entre pantallas y avisos:** confirmar que Ventas del día, Reportes por periodo, Historial de
  cortes, Valor de inventario y el corte Z muestran exactamente las mismas cifras ante los mismos movimientos, y que los
  avisos (el puerto genérico de avisos, por donde avisa lo nuevo) reflejan esos datos sin errores ni datos de más.
  Telegram está en pausa: aquí no se audita como función; en el área 6 sí, como posible fuga de datos.

Dónde mirar: `ApiCredito.cs`, `RegistroCredito.cs`, `Abonar.razor`, `CreditoDelCliente.razor`,
`CreditoPorRevisar.razor`, `VerificarTransferencias.razor`, `ApiCompras.cs`, `RegistroCompras.cs`, `ApiFacturas.cs`,
`RegistroFacturas.cs`, `LectorCfdi.cs`, `RecibirConFactura.razor`, `Kardex.cs`, `ApiPromociones.cs`,
`RegistroPromociones.cs`, `PromocionesDeLaVenta.cs`, `EscalasMayoreo.razor`, `AbrirPaquete.razor`, `ApiReportes.cs`,
`ApiReportesInventario.cs`, `ApiTelegram.cs` y `MotorTelegram.cs`.

## Entregable

Un informe en `docs/auditorias/auditoria-2-informe.md`, en un PR de solo documentos:

1. **Resumen de una página:** lo más grave primero, qué se recomienda arreglar antes de seguir con varias sucursales, y
   el veredicto de **listo / no listo para varias sucursales** frente a esta barra mínima: 0 hallazgos críticos
   abiertos, 0 datos reales en los dos repositorios, respaldo y restauración comprobados, y parte B ejecutada en la
   sucursal 2.
2. **Hallazgos por área,** cada uno con: ID estable (`A1-01`, `A3-01`…), gravedad (**crítico**: se pierde dinero, datos
   o una venta; **alto**: detiene o engaña al cajero; **medio**; **bajo**, agrupados por pantalla o módulo si son
   cosméticos), nivel de evidencia (`comprobado-ejecución`, `comprobado-código` o `inferencia`), archivo y línea, cómo
   se reproduce o ruta de disparo, y el arreglo que se propone con su tamaño. Incluye tres subsecciones breves al final
   del bloque: **decisiones vigentes a reconsiderar**, **documentos desactualizados o contradictorios** detectados en la
   ola 0, y **huecos en pruebas automatizadas** del área 3.
3. **Guion para la parte B (en la tienda):** lo que no se pudo ver en desarrollo, priorizado y con tiempo estimado para
   que quepa en una sesión de fin de semana, con paso a paso y las listas de control de antes y después.
4. **Las propuestas** del área 7 y la de productos por metro del área 9.
5. **Decisiones que le tocan al dueño,** en una lista corta, cada una con su recomendación.
6. **Lo medido:** tiempos, memoria y crecimiento simulado a 6–12 meses, con el método y la máquina.
7. **La curva de aprendizaje** del área 10: una tabla por tarea del cajero (primera hora, unos días, siempre cuesta),
   los conocimientos mínimos, y lo que convendría poner en un manual o en una hoja junto a la caja.
8. **El puente** del área 11: la tabla de las funciones de eleventa 5 (si la tienda la usa, quién la hace hoy y qué
   pasa mientras conviven), con sus fuentes y su fecha, y la lista ordenada de lo que conviene agregar al puente y de
   lo que no.

Los arreglos no van en ese PR. Después de leerlo, el dueño dice cuáles se hacen y en qué orden.

## Resolución y revisión final

Esto es la etapa de después del informe, cuando el dueño ya dijo qué se arregla.

- **Cada punto lo revisa quien lo resolvió.** El agente que arregla un hallazgo comprueba él mismo que quedó resuelto
  (la prueba que antes fallaba, la medición repetida, el paso a paso en pantalla o en el celular) y lo deja anotado en
  su PR con el ID del hallazgo (`A3-01`, etc.). No hay una revisión intermedia del orquestador punto por punto.
- **El orquestador hace una sola revisión, al final.** Cuando ya no queda nada en curso, recorre el informe hallazgo
  por hallazgo (por ID canónico, sin contar duplicados) y dice de cada uno: **cubierto** (con el PR y la evidencia),
  **cubierto a medias**, **sin cubrir**, **pendiente en tienda**, o **fuera** (el dueño pidió expresamente no
  corregirlo; esos no cuentan en contra).
- **Entrega una puntuación final de 0 a 100,** objetiva y comparable entre auditorías, que refleja qué tan confiable es
  la resolución: no cuántos puntos se tocaron, sino cuánto se puede confiar en que lo arreglado quedó arreglado.
  - **Pesos por gravedad:** Crítico = 10, Alto = 5, Medio = 2, Bajo = 1 (los marcados «fuera» se excluyen del total).
  - **Valor por estado:** **cubierto** = 100 %; **cubierto a medias** (incluye cualquier «resuelto» sin evidencia o cuya
    evidencia el orquestador no pudo repetir) = 50 %; **pendiente en tienda** (lo que solo se puede comprobar en la
    sucursal y aún no se comprobó) = 50 % hasta que se vea; **sin cubrir** = 0 %.
  - **Fórmula:** `puntuación = 100 × (puntos obtenidos / puntos posibles)`, redondeada al entero. Va acompañada de su
    desglose (cuántos de cada gravedad en cada estado) y de la lista de lo que falta.
- **Dónde queda:** en `docs/auditorias/auditoria-2-revision.md`, en un PR de solo documentos.
