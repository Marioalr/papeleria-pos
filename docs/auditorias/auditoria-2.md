# Auditoría 2: una sucursal, de punta a punta (solicitud)

> **Solicitud, sin ejecutar** (2026-11-30). Este documento dice qué se audita, con qué reglas y cómo se entrega. La
> auditoría todavía no se corre y no se toca código.
>
> **Numeración.** Es la segunda del repositorio. La **auditoría 1** es «la auditoría antes de cerrar el piloto»
> (2026-11-03 a 2026-11-07, PR #156): sus decisiones están en [el plan](../plan.md#2026-11-04-la-auditoría-antes-de-cerrar-el-piloto)
> y lo que dejó pospuesto, en la tabla de recomendaciones del mismo plan. No tenía número; desde esta se numeran.
>
> **Cuándo se corre.** Cuando esté en `main` la parte que completa el puente: que el POS mande en el catálogo y lo
> escriba en eleventa ([catálogo único](../propuestas/central-catalogo-unico.md), pasos A1 a A4). Se audita ese `main`,
> y el informe dice sobre qué commit se hizo, de este repositorio y del de la app.

## Alcance

- **Una sola sucursal a la vez.** Vale igual para la matriz y para la sucursal 2. **No** se evalúa el modo servidor ni
  la lógica de varias sucursales: quedan fuera el modo central, la bandeja de subida, la identidad de la instalación,
  la réplica y los diseños de [`servidor-remoto.md`](../servidor-remoto.md) y de `docs/propuestas/central-*.md`. Si
  ese código rompe algo de una sucursal con todo lo del central **apagado**, eso sí es hallazgo.
- **Topología.** Una sucursal trabaja con **1 o 2 cajas en PC más 1 o 2 celulares** con la app (Kotlin). Una sucursal
  de 1 PC debe poder pasar a 2 PC **en cualquier momento, sin fricción ni fallos de concurrencia**.
- **Con eleventa y sin él.** Hoy la tienda convive con eleventa por el puente y lo irá dejando poco a poco, sin día de
  corte. Se audita la sucursal en los tres estados: eleventa manda, el POS manda en el catálogo, y sin eleventa.
- **Los dos repositorios:** este (`Marioalr/papeleria-pos`: servicio, caja de Windows, interfaz, puente e impresiones) y
  el de la app (`Marioalr/papeleria-pos-android`).

## Reglas de ejecución

- **Solo lectura.** La auditoría no modifica código, no abre PR con arreglos y no cambia ninguna configuración. Los
  arreglos son otra etapa, que el dueño autoriza después de leer el informe.
- **Nada se da por hecho sin abrir el archivo.** Cada hallazgo cita archivo y línea del commit auditado, y dice si se
  **comprobó** (se leyó el código, se corrió una prueba, se midió) o si es **inferencia**. Un comportamiento que solo se
  supone no entra como hallazgo: entra como pregunta.
- **Lo que solo se ve en Windows se dice así.** La ventana de la caja y el foco real del WebView no se pueden ver desde
  la máquina de desarrollo: lo que no se pudo ver va a una lista de «por comprobar en la tienda», con el paso a paso
  para que el dueño lo mire un fin de semana.
- **El celular sí se ve desde la máquina de desarrollo.** Ahí mismo se corrió la suite de pruebas de la app, con el
  celular conectado. El agente que audita la app **pide expresamente** al dueño lo que necesita en cada momento
  («conecta el celular», «desbloquéalo», «acepta la depuración», «abre la app») y espera a que esté hecho; no da nada
  por visto si no lo pidió y lo vio. Nunca desinstala la app ni borra sus datos.
- **Sin la tienda.** No hay conexión a ningún equipo de la tienda ni a sus bases. Se trabaja con la base ficticia, el
  simulador de cajas (`simular-cajas`) y, para el puente, copias locales de eleventa (nunca la de referencia).
- **Sin datos reales.** Al repositorio y al informe no entran códigos de producto, importes de ventas, contadores,
  series, direcciones ni nombres reales. Ningún PIN, llave ni clave en archivos, comandos o registros.
- **Medir, no opinar, donde se pueda.** Rendimiento y memoria llevan número, cómo se midió y en qué máquina. Las
  suites se corren como las corre el CI; una prueba inestable se reporta, no se reintenta hasta que pase.
- **Las reglas del proyecto son parte del criterio:** todo con teclado; F12 confirma el cobro, sin tope de cambio ni
  segundo Enter; los permisos de Administración son solo Puede o No; primero lo que eleventa ya hace; arreglos con el
  equipo que ya hay, sin listas de compras.
- **Cuidar el gasto.** La auditoría 1 se cortó la primera vez por lanzar demasiados buscadores a esfuerzo máximo. Esta va
  por áreas, con pocos agentes por área y verificación de cada hallazgo antes de darlo por bueno.

## Dónde se corre y con qué

En dos partes, porque cada lugar ve cosas que el otro no:

| | Parte A: en la PC de desarrollo | Parte B: en la sucursal 2, un fin de semana |
|---|---|---|
| Qué es | Casi toda la auditoría: leer el código de los dos repositorios, correr las suites, el simulador de cajas, el puente contra copias de eleventa | Lo que solo se ve en Windows, con el equipo y la red de verdad |
| Áreas | 3, 4, 5, 6, 7, 8, 9 y 11 completas (la 5, con el celular conectado a esta PC; la 11, contra copias locales de eleventa); de la 1 y la 2, lo que se deduce del código | 1 y 2 (el foco y la postura con mouse y teclado, con Word y WhatsApp abiertos), los tiempos y la memoria en esa PC, y de la 5 solo lo que depende de la red de la tienda (alcance del Wi-Fi, reconexión al caminar por la tienda) |
| Por qué ahí | Están los dos repositorios, las suites, el Firebird de prueba, las copias y las herramientas de Android con las que ya se probó la app en el celular; se puede forzar la concurrencia con muchas cajas simuladas y repetirla; no toca la tienda | Esa PC tiene eleventa y el POS como se usan: es donde se nota un foco perdido, un atajo que no llega o una espera que en desarrollo no existe |
| Quién | Los agentes; para la app, el dueño conecta y desbloquea el celular cuando el agente se lo pide | El dueño con una sesión de Claude en esa PC, siguiendo la lista de pasos que sale de la parte A |

**La parte B no es correr la auditoría en la caja.** Es producción: no se instala nada sin aprobación, no se corre nada
pesado con la tienda abierta, y todo lo que escribe (el simulador, las ventas de prueba) va a **una base de prueba
aparte**, con el puente apagado en esa instancia. Nunca contra la base real ni contra el eleventa real.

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
- Word, WhatsApp de escritorio y el lector, que ya están: son el flujo que se observa.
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

Dónde mirar: `src/PapeleriaPos.Interfaz/wwwroot/caja.js` y `caja.css`, `Componentes/PantallaVenta.razor`,
`src/PapeleriaPos.Caja/` (`MainWindow.xaml.cs`, `PanelDeHerramientas.cs` y las herramientas), y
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

- **Causas de caídas, congelamientos y cierres inesperados,** y fugas de memoria o de recursos: hilos, temporizadores,
  conexiones, manejadores de archivo, suscripciones de eventos, circuitos de Blazor, memoria gráfica del WebView,
  imágenes y PDF en memoria. En el servicio, en la caja de Windows y en la página del celular.
- **Integridad ante fallos:** que no se pierda un ticket en curso con un cierre abrupto o un corte de luz (caja y
  servicio), y que registrar la venta y descontar el inventario sea atómico: o todo o nada, también con el puente y
  con las impresiones dentro de la venta.
- **Concurrencia local que escala (de 1 a 2 o más PC, más la app, a la vez):** bloqueos de la base, folios de ticket
  repetidos, carreras en el inventario y en el cobro de una misma impresión, y los conflictos al **sumar una segunda PC
  a una sucursal que trabajaba con una sola** (alta de la caja, letra y folios, turnos, la copia local, contingencia,
  la «única caja»). Y el camino de regreso: quitar una PC.

Dónde mirar: `RegistroCaja.cs`, `ApiCaja.cs`, `ApiContingencia.cs`, `AlmacenLocal.cs`, `Contingencia.cs`, `ApiCajas.cs`,
`BaseContraApagones.cs`, el puente (`src/PapeleriaPos.Eleventa/`, `EnvioVentasEleventa.cs`) y el simulador
(`src/PapeleriaPos.Herramientas/Simulador/`). Revisar también lo que la auditoría 1 dejó **pospuesto** en el plan.

### 4. Optimización y rendimiento

Cuellos de botella que se puedan quitar para ahorrar recursos y acelerar lo que se repite en hora pico: consultas (las
que traen de más, las que se repiten por petición, índices que faltan), algoritmos, scripts de la página, lo que se
vuelve a pintar sin necesidad y los procesos de fondo (lectura de eleventa, respaldos, vigilancia de impresoras,
avisos). Con las metas que ya existen: escanear en menos de 100 ms, buscar en menos de 300 ms, cobrar en menos de
500 ms, y el servicio en menos de 300 MB sin crecer de un día a otro. Cada propuesta, con lo que se gana y lo que cuesta.

### 5. La app en Kotlin

En sus dos papeles reales:

1. **Caja adicional en hora pico.** Con las PC ocupadas, alguien de total confianza cobra en el celular: velocidad y
   estabilidad.
2. **Movilidad en la tienda.** Conteos de inventario a distancia y escaneo rápido de productos grandes, estorbosos o
   lejos de la caja, sin llevarlos al mostrador: sacar el celular de la bolsa, escanear y listo.

Y además: estabilidad en la red local y reconexión; el ciclo de vida (sacarla del bolsillo, bloquear y desbloquear,
cambiar de app, que Android mate el proceso) **sin perder el carrito ni el conteo**; y la ergonomía para usarla aprisa
con una mano. Qué pasa con dos celulares a la vez, y con el celular y una PC sobre el mismo ticket o el mismo producto.

**Quién la audita.** El orquestador le encarga esta área a **la sesión que desarrolló la app**: conoce el código, ya
tiene armado el camino para compilar, instalar y probar en el celular desde la PC de desarrollo, y sabe qué pedirle al
dueño. Para que no se califique sola, cada hallazgo y cada «está bien» de esta área lleva su evidencia (archivo y línea,
la prueba que corrió, lo que se vio en el celular), y el orquestador manda a otro agente a verificar los hallazgos
críticos y altos antes de darlos por buenos. Sigue siendo solo lectura: esa sesión no arregla nada durante la auditoría.

Dónde mirar: el repositorio de la app (`app/`, `pos/`, `escaner/`, `nucleo/` y su `docs/`) y, de este lado,
`ApiCobroDelCelular.cs`, `ApiConteosDelCelular.cs`, `SesionesCelular.cs` y [`celular-como-caja.md`](../celular-como-caja.md).

### 6. Seguridad (preparación para el modo servidor)

Es el único punto que mira hacia el modo servidor, **sin evaluar lo ya hecho para el servidor**.

- Vulnerabilidades que ya están en el código de una sucursal, escritorio y app, y que **dañarían al servidor o se
  podrían explotar al conectarse a internet:** inyección (SQL, comandos, HTML en la página, rutas de archivo),
  validación de entradas, manejo de secretos y credenciales, deserialización, permisos locales de archivos y del
  servicio, tráfico sin cifrar, lo que pasa sin llave desde la misma PC, sesiones y llaves de cajas y celulares,
  archivos que llegan de fuera (PDF, imágenes, Excel, CFDI, el archivo de traspaso), y dependencias con fallos conocidos.
- **Sin el factor humano:** lo que haga el cajero se cubrirá después en los manuales. Aquí solo la defensa técnica.
- **Datos reales en el repositorio.** La regla es que nunca entran ([plan](../plan.md)): ni códigos o nombres de productos,
  importes, contadores, folios, series, direcciones, nombres de personas o de equipos, ni precios, costos o márgenes de la
  tienda. Revisar que se cumple en los dos repositorios, **también en su historia** (commits viejos, no solo los archivos de
  hoy), en las pruebas, los documentos, los ejemplos y las descripciones de los PR. Lo que se encuentre se reporta con el
  archivo o el commit y de qué tipo es, **sin copiar el dato al informe**, y con la propuesta para quitarlo (del archivo, y de
  la historia si hace falta). Ya pasó más de una vez que algo así llegó a subirse a una rama; no se ha revisado si algo quedó en la historia.

Dónde mirar: `SeguridadCajas.cs`, `LlaveDelServicio.cs`, `ApiCajas.cs`, `IntentosPorAparato.cs`, los scripts de
`instalacion/`, y en la app, dónde guarda su llave y cómo habla con la caja principal.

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

- **Quien lo revisa no conoce el sistema.** Lo hace un agente aparte, que empieza de cero: no lee el código, los
  documentos del repositorio ni los demás hallazgos antes de usarlo. Solo tiene la aplicación corriendo, con los
  permisos de un cajero y datos inventados, y lo que la pantalla le diga. Cuando se atore, primero anota dónde y por qué,
  y solo después puede consultar la ayuda que tendría un cajero (la de la propia pantalla y los manuales para cajeros,
  si existen).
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
  tienen movimiento y de cuándo) y por lo que el dueño ya dijo en los documentos. Sin traer cifras: basta «se usa a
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

## Entregable

Un informe en `docs/auditorias/auditoria-2-informe.md`, en un PR de solo documentos:

1. **Resumen de una página:** lo más grave primero, y qué se recomienda arreglar antes de seguir con varias sucursales.
2. **Hallazgos por área,** cada uno con: gravedad (**crítico**: se pierde dinero, datos o una venta; **alto**: detiene
   o engaña al cajero; **medio**; **bajo**), archivo y línea, cómo se reproduce o por qué se sabe, si está comprobado o
   es inferencia, y el arreglo que se propone con su tamaño.
3. **Lo que no se pudo ver** y hay que mirar en la tienda, con su paso a paso.
4. **Las propuestas** del área 7 y la de productos por metro del área 9.
5. **Decisiones que le tocan al dueño,** en una lista corta, cada una con su recomendación.
6. **Lo medido:** tiempos y memoria, con el método.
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
  su PR con el número del hallazgo. No hay una revisión intermedia del orquestador punto por punto.
- **El orquestador hace una sola revisión, al final.** Cuando ya no queda nada en curso, recorre el informe hallazgo
  por hallazgo y dice de cada uno: **cubierto** (con el PR y la evidencia), **cubierto a medias**, **sin cubrir**, o
  **fuera** (el dueño pidió expresamente no corregirlo; esos no cuentan en contra).
- **Entrega una puntuación final de 0 a 100,** que refleja qué tan confiable es la resolución: no cuántos puntos se
  tocaron, sino cuánto se puede confiar en que lo arreglado quedó arreglado. Pesa más lo crítico y lo alto que lo medio
  y lo bajo; un punto «resuelto» sin evidencia, o cuya evidencia el orquestador no pudo repetir, cuenta como a medias; lo
  que solo se puede comprobar en la tienda y aún no se comprobó se dice aparte y baja la puntuación hasta que se vea.
  La puntuación va con su desglose (cuántos de cada gravedad en cada estado) y con la lista de lo que falta.
- **Dónde queda:** en `docs/auditorias/auditoria-2-revision.md`, en un PR de solo documentos.
