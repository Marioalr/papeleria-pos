# Auditoría 2 · Informe

> Informe final de la auditoría 2, 2026-12-03. Los arreglos no van aquí: después de leerlo, el dueño dice cuáles se hacen
> y en qué orden. La revisión de lo arreglado irá en `auditoria-2-revision.md`.

**Qué se auditó**

- POS: commit `2a39a386`. Mientras tanto `main` avanzó a `5b525b6f` (#304, «Central, paso 5», fusionado el 2026-12-03).
  Cada hallazgo dice si sigue en `main`. Después entró #319 (`3877be75`): cambia datos de ejemplo por inventados y no toca
  el código que citan los hallazgos.
- App Android: commit `886dea4` (versión 0.5.9). Después entró #39, solo con datos de ejemplo.

**Cómo leer este informe**

- **Gravedad.** **Crítico:** se pierde dinero, datos o una venta. **Alto:** detiene o engaña al cajero, o deja la tienda en
  manos de otro. **Medio.** **Bajo:** los cosméticos van agrupados por pantalla o módulo.
- **Evidencia.**
  - **ejec** (comprobado-ejecución): se corrió y se vio.
  - **cód** (comprobado-código): se leyó la ruta completa en el código.
  - **inf** (inferencia): falta verla en la tienda.
- **«Verificado en la ola 3»:** un segundo agente trató de tumbar el hallazgo y no pudo. A veces le cambió la gravedad.
- **«Decisión vigente»:** el código hace lo que el dueño decidió. Va para reconsiderar, no como error.
- **Palabras del POS:**
  - **la bandeja:** lo que una caja cobra sin conexión, guarda y sube después;
  - **el puente:** la parte que lee y escribe en eleventa;
  - **la llave de caja:** la clave larga con que cada PC o celular se presenta ante el servicio;
  - **E1, E2, E3:** eleventa manda; el POS manda en el catálogo; ya sin eleventa;
  - **parte B:** lo que solo se puede ver en la tienda.
- **Archivo y línea:** los del commit auditado `2a39a386`, o `886dea4` en la app. Si en `main` se movieron, la tabla del
  apéndice C da la línea nueva.

---

## 1. Resumen de una página

### Veredicto: **NO LISTO** para varias sucursales

| Barra mínima | Cómo está hoy | ¿Cumple? |
|---|---|---|
| 0 críticos abiertos | 1 abierto: A5-01, el celular cobra dos veces el mismo ticket | **No** |
| 0 datos reales en los dos repositorios | Ver el detalle abajo | **No** |
| Respaldo y restauración comprobados | Ver el detalle abajo | **No** |
| Parte B ejecutada en la sucursal 2 | No se hizo: esta auditoría corrió el jueves 3 sin el equipo de la tienda; la parte B queda para un fin de semana | **No** |

**Datos reales en los repositorios.**

- **Ya hecho:**
  - Los dos `main` están limpios: el del POS con #319 y el de la app con #39, los dos fusionados. El árbol del POS ya con
    #319 pasó el revisor local sin ningún acierto.
  - Un revisor local, antes de cada push, frena datos reales.
  - Los dos repositorios piden aprobación para cada corrida de Actions de alguien de fuera.
- **Falta:**
  - Mandar el pedido al soporte de GitHub. Está escrito y no se ha enviado.
  - Quedan copias en el historial, en referencias de PR viejos, en commits huérfanos y en cuerpos de PR.

**Respaldo y restauración.**

- **Comprobado en Linux:**
  - El respaldo diario pasa la revisión de integridad.
  - La restauración aguantó 26 de 26 apagones simulados.
- **Lo que falla:**
  - Los respaldos están en el mismo disco que la base (A12-04).
  - Un apagón a media migración o a media actualización deja la caja sin arrancar (A12-02, A12-03).
  - Nada se probó en Windows ni en la tienda.

**`main` (`5b525b6f`) en una sucursal sin central.** No cambia la venta, el corte ni las migraciones: se comprobó corriendo.
Sí agrega una ruta que enciende el central con solo una llave de caja (AD-01) y una tarjeta «Central» en Configuración
(AD-02). Ningún hallazgo del commit auditado quedó arreglado en `main`.

### Lo más grave, en orden

1. **A5-01 · crítico.**
   - Qué pasa: después de un cobro del celular que quedó «en duda», volver a cobrar puede registrar otra venta.
   - Resultado: faltante en el corte, el inventario baja dos veces y van dos ventas a eleventa.
2. **AD-01 · alto, nuevo en `main`.** Arreglado por el #324 (2026-12-03); nunca llegó a la tienda.
   - Qué pasa: con la llave de cualquier caja, también la del celular, y sin ningún PIN, la sucursal se enlaza con un
     «central» ajeno. Le sube toda la base y cada venta nueva.
   - Pasa aunque el central venga apagado de fábrica.
3. **A6-10 · alto, decisión vigente.**
   - Sin ningún PIN se cambian los PIN y los permisos de los usuarios.
   - La bitácora culpa al dueño.
4. **A9-01 · alto.**
   - La bandeja «sin conexión» no revisa permisos ni PIN.
   - Por ahí entran ventas, salidas de efectivo y cortes sin permiso ni rastro.
5. **A12-02 y A12-03 · altos.**
   - Un apagón a media migración deja la base sin arrancar nunca más.
   - Uno a media actualización deja el servicio deshabilitado, y el instalador dice «quedó instalada».
6. **A12-04 · alto.**
   - Los respaldos viven en el mismo disco que la base.
   - La caja promete un «respaldo fuera de la tienda» que no existe.
7. **A9-51b · alto.** Una venta pagada con una transferencia rechazada, o sin verificar, se devuelve en efectivo y sin
   autorización.
8. **A5-02 · alto.** Cerrar «Cobrar» en el celular mientras cobra puede dejar sin cobrar lo que se escanea después.
9. **A6-01 · alto.** Hubo datos reales de la tienda en los dos repositorios públicos. La limpieza va a medias.
10. **A8-03 · alto si se confirma.**
    - Una impresión que tarda en salir puede quedar como «0 de 3» aunque salga completa.
    - Solo la tienda lo decide.

### Qué arreglar antes de abrir otra sucursal

Tamaños: **chico** = unas horas, **mediano** = uno o dos días, **grande** = más.

1. **A5-01 y A5-02**, juntos (mediano y chico).
2. **AD-01** (chico). **Hecho en el #324.**
   - pedir el PIN al enlazar;
   - enlazar solo desde la PC del servicio;
   - aceptar solo direcciones de NetBird;
   - mejor aún, que la ruta venga apagada de fábrica.
3. **Instalación y respaldos:**
   - **A12-02**, un respaldo antes de migrar (mediano);
   - **A12-03**, que el instalador reconozca el corte y rehabilite el servicio (chico);
   - **A12-04**, una segunda copia en otro disco, en otra PC o en una USB si ya hay una (chico).
4. **A9-01 y A9-02** (mediano y chico):
   - la bandeja revisa los permisos;
   - lo que no cuadra entra «por revisar».
5. **A6-10.** Lo decide el dueño (regla R-C4).
   - **Ya, lo mínimo (mediano):** PIN para usuarios y permisos, para quitar un equipo y para enlazar; la llave del celular,
     sin administración.
   - **Antes de encender el central:** la sesión completa en el servicio (grande).
6. **A9-51b** (chico).
7. **Terminar la limpieza de datos:**
   - mandar el pedido al soporte;
   - editar los cuerpos de PR que faltan.
8. **A12-01 en el código** (chico): el actualizador solo acepta corridas de `main` del propio repositorio.
9. **Correr la parte B** (sección 3). Primero A8-03, la restauración en la instancia de prueba y el Wi-Fi (A6-12).

### Conteo después de deduplicar y verificar

Cada ID canónico cuenta una vez; un grupo de bajos cuenta como uno.

| Crítico | Alto | Medio | Bajo | Por comprobar, sin gravedad | Decisión sin gravedad | Total |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 10 (uno de ellos, A8-03, por confirmar en la tienda) | 73 | 44 | 1 (A1-08) | 1 (A5-D1) | 130 |

**Para la revisión final**, con los pesos de la solicitud (crítico 10, alto 5, medio 2, bajo 1), los puntos posibles son
**250**.

**Lo que cambió la verificación.**

- **Bajaron de alto a medio:** A1-01, A6-12, A8-02, A9-50 y A12-01.
- **Nuevo, alto:** A9-51b, que separa la parte más grave de A9-51.
- **Descartado:** ninguno (apéndice A).

---

## Índice de hallazgos

Estado en `main` `5b525b6f`:

- **sigue:** el código no cambió, o cambió sin tocar el hallazgo;
- **crece:** #304 lo hace más grande;
- **nuevo:** solo existe en `main`.

La app no cambió: todo lo del área 5 sigue.

| ID | Gravedad | Área | Título corto | En `main` |
|---|---|---|---|---|
| A5-01 | **crítico** | 5 Celular | Un ticket «en duda» se cobra dos veces | sigue |
| AD-01 | **alto** | Delta | Con una llave de caja y sin PIN, la sucursal se enlaza a un central ajeno y le sube la base | **nuevo** · arreglado (#324) |
| A5-02 | **alto** | 5 Celular | Cerrar «Cobrar» mientras cobra borra lo escaneado después | sigue |
| A6-01 | **alto** | 0 y 6 Datos | Datos reales de la tienda en repositorios públicos | a medias (2.0) |
| A6-10 | **alto** · decisión | 6 Seguridad | Con una llave de caja se toma la tienda sin PIN | **crece** (AD-01) |
| A9-01 | **alto** | 9 Control | La bandeja «sin conexión» no revisa permisos ni PIN | sigue |
| A9-51b | **alto** | 9 y 13 | Transferencia rechazada o sin verificar, devuelta en efectivo | sigue |
| A12-02 | **alto** | 12 Instalación | Apagón a media migración: la base no vuelve a arrancar | sigue |
| A12-03 | **alto** | 12 Instalación | Apagón a media actualización: servicio deshabilitado y «quedó instalada» | sigue |
| A12-04 | **alto** | 12 Instalación | Respaldos en el mismo disco; la caja promete uno fuera | sigue |
| A8-03 | **alto, por confirmar** | 8 Impresiones | Impresión lenta verificada como incompleta | sigue |
| A0-01 | medio | 0 Reglas | El catálogo desde el POS se prende sin «Recibir mercancía» | sigue |
| A0-03 | medio | 0 Documentos | La guía de la sucursal 2 manda el turno compartido | sigue |
| A1-01 | medio | 1 Teclado | El lector por puerto tira lo escaneado con la caja detrás | sigue |
| A1-02 | medio | 1 Teclado | F1 y F2 cobran aunque al cobro se llegó con clic o Tab | sigue |
| A1-03 | medio | 1 Teclado | Esc en el cobro deja la tarjeta o la transferencia | sigue |
| A1-04 | medio | 1 Teclado | Siete tareas de Inventario abren sin cursor | sigue |
| A1-05 | medio | 1 Teclado | Listas de compras y órdenes solo con mouse | sigue |
| A1-06 | medio | 1 Teclado | Tras imprimir etiquetas, el cursor queda atrapado | sigue |
| A1-07 | medio | 1 Teclado | Las ventanas encima no retienen el Tab | sigue |
| A2-01 | medio | 2 Pantalla | F2 enseña una sola tarjeta a la resolución real | sigue |
| A2-02 | medio | 2 Pantalla | La tarjeta elegida en F2 casi no se distingue | sigue |
| A2-03 | medio | 2 Pantalla | El contador de impresiones tarda hasta 45 s | sigue |
| A2-04 | medio | 2 Pantalla | El corte del turno no avisa impresiones por cobrar | sigue |
| A2-05 | medio | 2 Pantalla | Los tickets en espera no dicen desde cuándo | sigue |
| A3-01 | medio · decisión | 3 Pruebas | Lo que el puente escribe en eleventa no lo prueba el CI | sigue |
| A3-02 | medio | 3 Estabilidad | Con la impresora de Windows, «impreso» es «Windows lo recibió» | sigue |
| A3-03 | medio | 3 Estabilidad | Un trabajo de fondo que truena detiene el servicio sin reinicio | sigue |
| A3-50 | medio | 3 Integridad | El folio impreso de un cobro lento no existe en la principal | sigue |
| A3-51 | medio | 3 Integridad | Lo que sube durante el corte Z queda fuera del corte | sigue |
| A3-53 | medio · decisión | 3 Integridad | La principal sin conexión sigue el consecutivo sin letra | sigue |
| A4-01 | medio | 4 Rendimiento | La memoria del servicio no cumple la meta | sigue |
| A5-03 | medio | 5 Celular | Cerrar el envío del conteo y seguir contando lo borra | sigue |
| A5-04 | medio | 5 Celular | Un conteo de más de 500 o un ticket de más de 200 no se manda | sigue |
| A5-05 | medio | 5 Celular | Sin acuerdo de versiones entre la app y el servicio | sigue |
| A5-09 | medio | 5 Celular | El verificador no dice de cuándo es la copia | sigue |
| A5-O02 | medio | 5 Celular | Al volver a la app, un código a la vista se suma otra vez | sigue |
| A5-O04 | medio | 5 Celular | Dos conteos del mismo producto: el segundo reemplaza al primero | sigue |
| A6-02 | medio | 0 y 6 Datos | Datos reales alcanzables por referencias de PR viejos | sigue (pedido sin enviar) |
| A6-03 | medio | 0 y 6 Datos | Conteos reales en commits huérfanos | sigue (pedido sin enviar) |
| A6-05 | medio | 0 y 6 Datos | Datos del catálogo real en documentos y pruebas | limpio en `main` (#319, #39) |
| A6-11 | medio | 6 Seguridad | El celular recibe hashes de PIN y datos de clientes | sigue |
| A6-12 | medio · decisión | 6 Seguridad | Todo viaja en claro por la red de la tienda | **crece** |
| A6-13 | medio | 6 Seguridad | Cualquier cuenta de Windows de la PC abre la llave de la caja | sigue |
| A6-14 | medio | 6 Privacidad | Las miniaturas borradas siguen en la base y en los respaldos | sigue |
| A6-15 | medio | 6 Privacidad | Los nombres de documentos se guardan para siempre | sigue |
| A6-16 | medio | 6 Privacidad | El paquete de soporte se lleva datos de clientes | sigue |
| A6-18 | medio | 6 Seguridad | El freno de PIN se salta cambiando de IP | sigue |
| A8-01 | medio | 8 Impresiones | Cobrar y cambiar una impresión a la vez desde dos cajas | sigue |
| A8-02 | medio · decisión | 8 Impresiones | «S» cobra debajo del costo, sin bitácora | sigue |
| A8-04 | medio | 8 Impresiones | La calibración mezcla toda la historia | sigue |
| A8-05 | medio | 8 Impresiones | El papel de la Configuración no sigue al inventario | sigue |
| A9-02 | medio | 9 Control | La bitácora acepta renglones inventados por la bandeja | sigue |
| A9-03 | medio | 9 Control | «Artículo común» no lo revisa el servicio en la caja | sigue |
| A9-04 | medio | 9 Control | La autorización de una merma no lleva monto | sigue |
| A9-05 | medio | 9 Control | «Con autorización» en 22 permisos sin ventana | sigue |
| A9-06 | medio | 9 Control | Sin conexión, la caja decide con una copia editable | sigue |
| A9-50 | medio | 9 Merma | Avisos de merma, fuera de corte y compras: solo por Telegram | sigue |
| A9-51 | medio | 9 Merma | La devolución en partes salta el tope del cajero | sigue |
| A9-52 | medio | 9 Merma | «No vendida» sin permiso ni bitácora | sigue |
| A9-53 | medio | 9 Merma | El conteo del día lo hace el mismo cajero y se aplica al instante | sigue |
| A9-54 | medio | 9 Merma | Con límite de efectivo, el cajero ve lo esperado | sigue |
| A9-56 | medio | 9 Merma | Lo cobrado en eleventa no entra a ningún corte del POS | sigue |
| A11-01 | medio | 11 Puente | El puente deja existencias negativas en eleventa | sigue |
| A11-02 | medio | 11 Puente | El sugerido de compra no ve lo vendido en eleventa | sigue |
| A11-03 | medio · decisión | 11 Puente | Mayoreo y costo cambiados en eleventa: sin aviso | sigue |
| A11-50 | medio | 11 Puente | La lectura se vuelve cuadrática y detiene la bandeja | sigue |
| A11-51 | medio | 11 Puente | Restaurar con turno propio atora el puente | sigue |
| A11-52 | medio | 11 Puente | Apagar «Escribir» con pendientes los pierde sin aviso | sigue |
| A11-53 | medio | 11 Puente | Apagar «el POS manda» no ofrece esperar | sigue |
| A11-54 | medio | 11 Puente | No se revisa la versión de eleventa | sigue |
| A11-55 | medio | 11 Puente | Un conteo a mano en eleventa con pendientes cuenta doble | sigue |
| A11-56 | medio | 11 Puente | No hay cuadre de punta a punta con eleventa | sigue |
| A12-01 | medio | 12 Instalación | El actualizador no comprueba de dónde viene el instalador | sigue (mitigado) |
| A12-05 | medio | 12 Instalación | Una versión vieja arranca sobre una base nueva | sigue |
| A12-06 | medio | 12 Instalación | Restaurar pierde hasta un día | sigue |
| A12-07 | medio | 12 Instalación | Caja 2 y principal en versiones distintas, sin aviso | sigue |
| A12-08 | medio | 12 Instalación | La actualización no pide permiso y pide un token con escritura | sigue |
| A13-01 | medio | 13 Dinero | Transferencias por verificar de más de 30 días desaparecen | sigue |
| A13-02 | medio · decisión | 13 Dinero | Devolución parcial de una promoción, en proporción | sigue |
| A13-50 | medio | 13 Compras | Compra a ciegas cerrada dos veces: doble kardex | sigue |
| A13-51 | medio | 13 Compras | Una factura sustituta se recibe otra vez | sigue |
| A13-52 | medio | 13 Compras | Cajas facturadas con el código de la pieza | sigue |
| A13-53 | medio | 13 Compras | Nota PDF: lo no leído se reparte en lo demás | sigue |
| A0-02 | bajo | 0 Reglas | La bitácora enseña costos sin «Ver costos» | sigue |
| A1-09 | bajo (grupo) | 1 Teclado | Teclado y flujo, menores | sigue |
| A2-06 | bajo | 2 Pantalla | «Impresiones (N)» no dice cuáles | sigue |
| A2-07 | bajo (grupo) | 2 Pantalla | Lo visual, menores | sigue |
| A3-04 | bajo | 3 Estabilidad | Las ventanitas de herramientas no sueltan su navegador | sigue |
| A3-05 | bajo (grupo) | 3 Estabilidad | Estabilidad y registro, menores | sigue |
| A3-54 | bajo (grupo) | 3 Integridad | Contingencia y cajas, menores | sigue |
| A4-02 | bajo | 4 Rendimiento | Renglón de «apertura del cajón» que nadie lee | sigue |
| A4-03 | bajo (grupo) | 4 Rendimiento | Trabajo dentro de peticiones sin necesidad | sigue |
| A4-04 | bajo (grupo) | 4 Rendimiento | Herramientas de prueba | sigue |
| A4-05 | bajo | 4 Rendimiento | Cada lectura del puente carga todo el catálogo | sigue |
| A5-06 | bajo | 5 Celular | En el piloto, la app ofrece tarjeta y transferencia | sigue |
| A5-07 | bajo | 5 Celular | Una falla del Keystore borra el alta | sigue |
| A5-10 | bajo | 5 Celular | Tarda hasta 30 s en notar que volvió la red | sigue |
| A5-11 | bajo | 5 Celular | En hora pico rehace la copia cada 30 s | sigue |
| A5-12 | bajo | 5 Celular | Huecos en las pruebas de la app | sigue |
| A5-O05 | bajo (grupo) | 5 Celular | Mensajes y textos de la app | sigue |
| A6-04 | bajo | 0 y 6 Datos | Conteos reales en el historial de un cuerpo de PR | sigue (pedido sin enviar) |
| A6-06 | bajo | 0 y 6 Datos | Una IP real y una huella de certificado como ejemplo | limpio en `main` (#319) |
| A6-07 | bajo | 0 y 6 Datos | Conteos del catálogo en un documento, un commit y cuerpos de PR | a medias |
| A6-08 | bajo | 0 y 6 Datos | Identificadores personales del autor y de una PC | a medias |
| A6-09 | bajo | 0 y 6 Datos | Un token inventado con forma de token real | limpio en `main` (#319) |
| A6-17 | bajo | 6 Seguridad | «Esta PC» se decide solo por 127.0.0.1 | sigue |
| A6-19 | bajo (grupo) | 6 Seguridad | Seguridad y privacidad, menores | sigue |
| A8-06 | bajo (grupo) | 8 Impresiones | Impresiones, menores | sigue |
| A8-07 | bajo | 8 Impresiones | Reporte de impresiones y corte no dan lo mismo | sigue |
| A9-07 | bajo | 9 Control | Lo esperado del turno sale por otra ruta | sigue |
| A9-08 | bajo | 9 Control | «Reimprimir» en «No» se salta | sigue |
| A9-09 | bajo (grupo) | 9 Control | Permisos mal agrupados | sigue |
| A9-10 | bajo (grupo) | 9 Control | Nada impide reescribir la bitácora o los cortes | sigue |
| A9-55 | bajo | 9 Merma | El reporte por cajero resta la devolución al vendedor | sigue |
| A9-57 | bajo (grupo) | 9 Merma | Lo demás del cuadre | sigue |
| A9-D50 | bajo · decisión | 9 Merma | Sin pedir el PIN otra vez, el faltante cae en quien dejó la sesión | sigue |
| A11-04 | bajo | 11 Puente | Devoluciones en eleventa de más de 31 días no llegan | sigue |
| A11-57 | bajo | 11 Puente | La hora de la PC nunca se compara con la de eleventa | sigue |
| A11-58 | bajo (grupo) | 11 Puente | Bandeja y lectura después de meses | sigue |
| A12-09 | bajo (grupo) | 12 Instalación | Instalación y respaldos, menores | sigue |
| A13-03 | bajo | 13 Dinero | Una transferencia se verifica y se rechaza a la vez | sigue |
| A13-04 | bajo | 13 Dinero | «Abrir paquete» sin Id: un segundo intento abre otra vez | sigue |
| A13-05 | bajo (grupo) | 13 Dinero | Cuadre de lo fiado y de las transferencias | sigue |
| A13-54 | bajo | 13 Compras | Lo que entró a costo 0 se promedia | sigue |
| A13-55 | bajo | 13 Compras | Tres «Efectivo» para el mismo día | sigue |
| A13-57 | bajo (grupo) | 13 Compras | Compras, facturas y cuadre, menores | sigue |
| AD-02 | bajo | Delta | La tarjeta «Central» sale en toda sucursal | **nuevo** · arreglado (#324) |
| A1-08 | por comprobar | 1 Teclado | Al volver a la caja, quizá el foco no regresa solo | sigue |
| A5-D1 | decisión | 5 Celular | Lo cobrado en el celular sale a nombre del cajero de la PC | sigue |

---

## Método

**Olas.** Cada ola dejó borradores en una carpeta de trabajo fuera de los repositorios.

| Ola | Qué | Agentes |
|---|---|---|
| 0 | Documentos contra el código; escaneo de datos reales; hoja de reglas vigentes; compuerta del dueño (una sola ronda de preguntas, contestada el 2026-12-03) | 2 |
| 1 | Área 10, un cajero nuevo, con un agente aislado que no leyó los documentos | 1 |
| 2 | Áreas 5 y 11 (a) antes. Lote A: áreas 1-2, 3 (a), 3 (b), 4, 6, 8 y 12. Lote B: áreas 9 (a), 9 (b), 11 (b), 13 (a), 13 (b) y, al final, la 7 | uno por área; el área 5, dos (código y emulador) |
| 3 | Verificación adversaria en 5 grupos (celular, llaves, merma, instalación y caja), cada uno con su instancia y su puerto. Delta contra `main` `5b525b6f`. Este informe | 7 |

**Reglas de trabajo.**

- Solo lectura de los repositorios.
- Cada agente con su base ficticia de `preparar-prueba`, su carpeta y su puerto.
- eleventa, solo con bases inventadas o con la estructura de una copia, sin filas.
- Las suites, filtradas y con candado.
- Ningún dato real en los borradores.

**Máquina.**

- La PC de desarrollo: Linux, 32 hilos, 31 GiB.
- Servicio en Debug, `net10.0`.
- Firebird 2.5.9 en un contenedor.
- Sin Windows, sin el equipo de la tienda y sin el celular. Lo que solo se ve allá quedó como «no concluyente» con su receta
  (sección 3).

**Suites en `2a39a386`.**

| Suite | Pasan | Fallan | Se saltan |
|---|---:|---:|---:|
| POS | 4,821 | 0 | 234 (228 de ellas necesitan Firebird; corridas a mano con el contenedor, pasan) |
| Impresiones | 465 | 0 | — |
| App (JVM, `886dea4`) | 982 | 0 | — |

**Lo que no se hizo.**

- No se revisaron las dependencias Gradle de la app contra fallos conocidos: haría falta bajar datos de internet.
- No se tocó ninguna base real.
- No se instaló nada en la tienda.

---

## 2. Hallazgos por área

### Duplicados: alias y canónico

| Alias (borrador) | Canónico | Por qué |
|---|---|---|
| A5-O01 (emulador) | **A5-01** | El mismo cobro doble, encontrado por dos caminos (emulador y código) |
| A5-O03 (emulador) | **A5-05** | Sin aviso de versión entre la app y el servicio |
| A5-08 (código de la app) | **A6-12** | La llave del celular y el PIN del alta viajan en claro |
| A0-04 (ola 0) | **A6-01** | Repositorios públicos: queda como «datos reales publicados» |
| A3-52 (área 3 b) | **A9-50** | «Llegó después del corte» y «no se pudo subir»: solo por Telegram. Mismo arreglo |
| A13-56 (área 13 b) | **A9-50** | Avisos de compras, solo por Telegram. Mismo arreglo |
| Extensión de 13 (a) sobre A9-51 | **A9-51b** | ID propio: más grave (alto) y con otro arreglo |
| «Bajos y menores» del área 6 | **A6-19** | No tenían ID |

**Cruces que se quedan separados**, porque cada uno lleva su propio arreglo:

| Hallazgo | Se cruza con | Cómo se relacionan |
|---|---|---|
| A9-02 | A9-01 | Misma raíz |
| AD-01 | A6-10 y A6-12 | AD-01 es su consecuencia nueva en `main` |
| A12-07 | A5-05 | Desfase de versiones: caja 2 contra principal, y app contra servicio |
| A9-07 | A9-54 | Lo esperado del turno, a la vista del cajero |
| A9-56 | A11-02 | Lo vendido en eleventa no entra al POS |
| A3-50 | A3-53 | Folios de la principal sin conexión |
| A4-05 | A11-50 | El costo de cada lectura del puente |
| A1-01 | Observación de la ola 3 | El lector como teclado con WhatsApp al frente; va a la parte B |

### 2.0 Datos reales publicados (ola 0 y área 6)

Por regla, aquí no se nombran commits, archivos ni líneas donde hubo o hay datos reales: solo el PR y el tipo de dato.

#### A6-01 · Alto · Los dos repositorios son públicos y tuvieron datos reales de la tienda (absorbe A0-04)

- **Evidencia:**
  - ejec: el escaneo de la ola 0, con un diccionario local, y GitHub consultado sin credenciales;
  - cód.
- **Qué pasa:** cualquiera puede leer y bajar los dos repositorios, con su historial. Los PR viejos y algunos commits
  sueltos se siguen abriendo aunque `main` ya no los tenga.
- **Decisión del dueño (2026-12-03):** los repositorios siguen públicos y se limpian. Lo que contradecía esto en la
  solicitud y en el plan («repositorio privado») queda como documento desactualizado.
- **Lo que ya se hizo:**
  1. La app: #39 reemplaza los datos de `main` por datos inventados. Fusionado.
  2. El POS: #319 hace lo mismo en pruebas, documentos, guiones y comentarios. Fusionado; el árbol de `main` ya con #319
     pasó el revisor local sin ningún acierto.
  3. Un revisor local frena datos reales antes de cada push, en los cuatro clones de trabajo. Nunca imprime los valores.
  4. Los dos repositorios piden aprobación para cada corrida de Actions de alguien de fuera. Ver también A12-01.
  5. El pedido al soporte de GitHub está escrito, pero **no se ha enviado**. Pide quitar:
     - las referencias de PR viejos;
     - los commits huérfanos;
     - la revisión original del cuerpo de #303.
- **Lo que falta:**
  - mandar el pedido al soporte;
  - editar los cuerpos de #139, #161 y #23 (lo puede hacer el dueño desde GitHub);
  - decidir qué se hace con los metadatos de autor en el historial (A6-08).
- **Arreglo restante:** chico (mandar el pedido, editar tres cuerpos).
- **En `main`:** a medias. Ver la tabla.

| ID | Gravedad | Tipo de dato | Dónde (solo por PR) | Estado |
|---|---|---|---|---|
| A6-02 | medio | La curva real del margen por tinta (#283); un contador de recibos de eleventa y datos de productos de prueba (#288); precios reales de copias en blanco y negro (#295) | Solo se alcanzan por las referencias de esos PR | En el pedido al soporte, sin enviar |
| A6-03 | medio | Conteos de la base real: productos e historial de ventas | Commits huérfanos de #303 y #304, que se abren por su identificador | En el pedido al soporte, sin enviar |
| A6-04 | bajo | Los mismos conteos | Historial de ediciones del cuerpo de #303 | En el pedido al soporte, sin enviar |
| A6-05 | medio | Nombres reales del catálogo, dos códigos de barras reales, un código interno de la tienda y precios reales | Documentos y pruebas de `main` en los dos repositorios | Limpio en los dos `main` (#319 y #39) |
| A6-06 | bajo | Una IP real de la red de la tienda y la huella de un certificado, usadas como ejemplo | Documentos de `main` | Limpio en `main` (#319) |
| A6-07 | bajo | Conteos y montos sueltos del catálogo | Un documento de `main`, un mensaje de commit, y los cuerpos de #139 y #161 | Documento: limpio (#319). Cuerpos: por editar. El mensaje queda en el historial |
| A6-08 | bajo | Correo personal del autor en los metadatos de los commits; un nombre de usuario de Windows | Historial; un documento; el cuerpo de #23 | Documento: limpio (#319). Cuerpo: por editar. Metadatos: lo decide el dueño (no se recomienda reescribir la historia) |
| A6-09 | bajo | Un token de prueba con forma de token real de Telegram. Es inventado | Una prueba | Cambiado por uno que se ve falso (#319) |

### 2.1 Áreas 1 y 2 · Teclado, foco y pantalla de la caja

Todo se midió en la instancia de prueba a **1366×728**, con la caja del navegador, sin Windows.

| ID | Gravedad | Evidencia | Dónde | Qué pasa | Arreglo (tamaño) | `main` |
|---|---|---|---|---|---|---|
| A1-01 | medio (antes alto) · verificado en la ola 3 | cód | `MainWindow.xaml.cs:553-554`; `LectorPorPuerto.cs:273-275, 426`; `EntregaDelLector.cs:70-71` | Con el lector configurado **por puerto COM** y la caja detrás (WhatsApp al frente), lo escaneado pita y se tira. Solo queda en Acerca de › Lector. Bajó a medio porque hoy ninguna PC documentada usa el lector por puerto: el de la caja 2 de la matriz se pasó a teclado. El plan ya lo decidió así («no se usa y se anota», decidido sin el dueño, por revisar): esto es un complemento, no lo contradice | Al volver la caja al frente, decir «se leyeron N códigos con la caja detrás: no entraron» (chico) | sigue |
| A1-02 | medio | ejec | `caja.js:925-931, 514-516`; `PantallaVenta.razor:4710-4711` | F1 y F2 cobran también cuando al cobro se llegó con un clic o con Tab, no solo después de F12 | F1 y F2 son del cobro solo si se entró con F12 en ese ticket (chico) | sigue |
| A1-03 | medio | ejec | `PantallaVenta.razor:4753-4770` | Esc en el cobro borra el efectivo, pero deja la tarjeta o la transferencia agregadas | Esc quita también las formas agregadas en ese cobro (chico) | sigue |
| A1-04 | medio | ejec | `Inventario.razor:247-251, 270-277, 292` | Siete tareas de Inventario abren sin cursor; el primer Tab se va a la barra de abajo | Enfocar el primer campo al abrir y la tarjeta al volver (chico) | sigue |
| A1-05 | medio | ejec | `Compras.razor:63`; `Ordenes.razor:54` (contra `Proveedores.razor:52-53`, que sí funciona) | Las listas de compras y de órdenes solo se abren con el mouse | Igual que Proveedores: Enter abre, flechas recorren (chico) | sigue |
| A1-06 | medio | ejec | `caja.js:1345-1350`; `Etiquetas.razor:334, 344`; `HojaCodigos.razor:134` | Después de imprimir etiquetas u hojas, el cursor se queda dentro de la hoja y las teclas de la caja no responden | Regresar el foco a la caja después de imprimir (chico) | sigue |
| A1-07 | medio | ejec | `Ventana.razor:26-39` | Las ventanas encima no retienen el Tab: el cursor se va detrás, invisible, y un Enter oprime lo de atrás | El resto de la página inerte mientras hay una ventana abierta (chico) | sigue |
| A2-01 | medio | ejec | `caja.css:1161`; `PantallaVenta.razor:7220-7227` | F2 enseña una sola tarjeta completa a la resolución real | Tarjeta compacta y la ayuda en un renglón (mediano) | sigue |
| A2-02 | medio | ejec | `caja.css:1165` | La tarjeta elegida en F2 tiene contraste de 1.17 a 1: casi no se distingue | Palomita y fondo con contraste de 3 a 1 o más (chico) | sigue |
| A2-03 | medio | cód | `EstadoCaja.razor:86, 121`; `PantallaVenta.razor:6266-6267` | El contador «Impresiones por cobrar» se refresca cada 45 s y con 0 ni aparece: el cajero cobra antes de verla | Refrescar al volver a la caja y al encolarse un trabajo (chico) | sigue |
| A2-04 | medio | ejec | `PantallaVenta.razor:7153-7174` | Al cerrar el turno no avisa que quedan impresiones por cobrar | Un renglón «quedan N impresiones por cobrar» en «Salir» (chico) | sigue |
| A2-05 | medio | ejec y cód | `PantallaVenta.razor:436` | Los tickets en espera no dicen desde cuándo esperan | «· 25 min» en la ficha; ámbar pasada media hora (chico) | sigue |
| A1-08 | por comprobar | inf | `MainWindow.xaml.cs` no devuelve el foco al volver; `HerramientasDeWindows.cs:131-161` | Al volver a la caja con Alt+Tab o tras Alt solo, quizá la primera tecla no llega al cuadro. Solo Windows lo dice (parte B, paso 6) | Si se confirma: devolver el foco a la página al activarse la ventana (chico) | sigue |

**Bajos, agrupados.**

- **A1-09 · Teclado y flujo** (ejec; `AvisoImpresion.razor:17-18, 36-45, 64`, `EstadoCaja.razor:55-62`,
  `PantallaVenta.razor:7223-7227`):
  - «Reintentar», «No imprimirlo» y «Verlo en pantalla» no tienen tecla;
  - un código escaneado con F7 u F8 abiertos se tira;
  - el dueño, al entrar con un turno ajeno abierto, cae en «Hacer el corte»;
  - después de Ctrl+U, el panel dice que no hay ventas;
  - las teclas muy rápidas caen en el lugar viejo.
  - Todos son chicos.
- **A2-06 · «Impresiones (N)» no dice cuáles** (cód; `TicketsEnEspera.cs:185-193`). Poner los nombres cortos debajo
  (chico).
- **A2-07 · Lo visual** (ejec; `EstadoCaja.razor:171-177`, `AvisosDeRed.cs:92-96`):
  - los chips de arriba pesan igual;
  - el chip sigue verde «Servicio aquí» con el servicio caído;
  - la barra de abajo no cambia en el cobro;
  - el aviso del lector tapa el cuadro de captura.

### 2.2 Área 3 · Estabilidad, integridad y huecos de pruebas

| ID | Gravedad | Evidencia | Dónde | Qué pasa | Arreglo (tamaño) | `main` |
|---|---|---|---|---|---|---|
| A3-01 | medio · decisión | cód y ejec | `tests/PapeleriaPos.Pruebas/Eleventa/EleventaDePrueba.cs:16-23`; `docs/migracion-eleventa.md:497` | Las 228 pruebas contra un Firebird de verdad (todo lo que el puente escribe en eleventa) nunca corren en el CI. A mano, con el contenedor, pasan todas | Un servicio de Firebird 2.5 en el job de Linux del CI (chico a mediano) | sigue |
| A3-02 | medio | cód | `src/PapeleriaPos.Caja/ImpresoraWindows.cs:18-53`; `src/PapeleriaPos.Impresion/ColaDeImpresion.cs:391-398` | Con la impresora de Windows (la de la sucursal 2), «impreso» quiere decir «Windows lo recibió», no «salió el papel». Con la impresora apagada, la caja dice «impreso» | Leer el estado del trabajo en la cola y avisar si no sale (mediano) | sigue |
| A3-03 | medio | cód | `src/PapeleriaPos.Servicio/Program.cs:375-384`; `instalacion/instalar-servicio.ps1:96-98` | Si un trabajo de fondo truena, el servicio se detiene con salida 0, y Windows no lo vuelve a arrancar | Salir con código distinto de 0 y marcar el reinicio también en las detenciones con error (chico) | sigue (`Program.cs:400-409`) |
| A3-50 | medio · verificado en la ola 3 | ejec | `src/PapeleriaPos.Interfaz/Transporte.cs:25, 140-151`; `ClienteCaja.cs:646-669, 2105-2133`; `Contingencia.cs:2144-2168`; `ApiContingencia.cs:53-54` | Un cobro tarda más de 2.5 s; la caja deja de esperar y lo cobra sin conexión con un folio de su serie. El servicio ya lo tenía, guarda el folio en línea y tira el impreso. El folio del papel no existe, o abre la venta de otro. Reproducido 6 de 300 veces con la base trabada. No toca el dinero: estorba una devolución después | Guardar el folio impreso como alias de la venta (chico) | sigue |
| A3-51 | medio | ejec | `src/PapeleriaPos.Datos/RegistroCaja.cs:249, 773-795`; `RegistroCredito.cs:601` | Lo que sube sin conexión al mismo tiempo que el corte Z de su turno no entra al corte ni queda «fuera de corte» (14 de 15 rondas) | Revisar dentro de la misma transacción si el turno ya se cerró (chico) | sigue |
| A3-53 | medio · decisión | ejec | `src/PapeleriaPos.Interfaz/Contingencia.cs:2016`; `ApiCajas.cs:97`; `PrincipalSinLetra.cs:29` | La caja principal sin conexión sigue el consecutivo sin letra. Si otra caja usó ese número en línea, buscar el folio impreso abre la venta de la otra | Una letra solo para lo que la principal cobra sin conexión. Lo decide el dueño (regla R-D4) | sigue |

**Bajos, agrupados.**

- **A3-04 · Las ventanitas de «Juntar imágenes» y «Quitar fondo» no sueltan su navegador al cerrarse**
  (cód; `src/PapeleriaPos.Caja/VentanitaDeHerramienta.cs:14-47`). Liberarlo al cerrar (chico); medirlo en la parte B.
- **A3-05 · Estabilidad y registro** (ejec y cód; `Contingencia.cs:784-813`, `ClienteCaja.cs:1711-1765`):
  - el latido de la caja muere con una cancelación que no es el cierre;
  - errores falsos en el registro cuando dos cajas abren el día a la vez;
  - las miniaturas de F2 tienen un tope por número, no por tamaño;
  - la memoria no regresa después de la hora pico;
  - un Excel grande sube el servicio ~150 MB;
  - con carga continua, el WAL (el archivo de cambios de SQLite) llegó a ~329 MB.
- **A3-54 · Contingencia y cajas** (ejec y cód; `RegistroCaja.cs:775-793`, `ApiContingencia.cs:74-81`,
  `ApiCajas.cs:162-174`):
  - la misma entrada o salida subida dos veces a la vez da 500;
  - quitar una PC no mira lo que tiene por subir;
  - un error que no es de red en un renglón no detiene la cola.

**Revisado sin hallazgo.** Se buscó en estos casos y todo quedó bien:

- **Cobro en línea:** con el mismo Id regresa la misma venta, aunque lleguen a la vez.
- **La bandeja:** no repite nada.
- **Devoluciones simultáneas:** no reembolsan dos veces.
- **Cinco `kill -9` a media venta:** todo cuadra.
- **33 s con el disco lleno:** todo cuadra y la base sigue sana.

### 2.3 Área 4 · Rendimiento

| ID | Gravedad | Evidencia | Dónde | Qué pasa | Arreglo (tamaño) | `main` |
|---|---|---|---|---|---|---|
| A4-01 | medio | ejec | `CatalogoEnMemoria.cs:296-330`; meta en `docs/plan.md:2150-2159` | El servicio no cumple la meta de memoria (menos de 300 MB): **257–273 MB** recién arrancado; ~420 MB al final de un día pico con el catálogo ×4; sin reiniciar, **+50–70 MB por día**. No es una fuga: la parte administrada se queda quieta (sección 6) | Decidir la meta con la medición de la tienda. Si hay que bajar: catálogo más compacto en memoria (mediano). Variables de entorno de .NET: no bastan (medido) | sigue |

**Bajos, agrupados.**

- **A4-05 · Cada lectura del puente carga todo el catálogo con seguimiento, aunque nada haya cambiado**
  - Evidencia: ejec. Cuesta ~28 KB por producto, cada 5 minutos.
  - Dónde: `src/PapeleriaPos.Eleventa/SincronizacionEleventa.cs:137-249`, `src/PapeleriaPos.Servicio/LecturaEleventa.cs:545`.
  - Arreglo: leer sin seguimiento y comparar antes (chico).
  - Sube a medio si la parte B ve la memoria del piloto claramente arriba de ~420 MB.
- **A4-02 · Un renglón de «apertura del cajón» por cada venta en efectivo, en tiendas sin cajón, que nada lee**
  - Evidencia: ejec. Es el 12 % del crecimiento de la base.
  - Dónde: `src/PapeleriaPos.Datos/RegistroCaja.cs:332-333`.
  - Arreglo: no escribirlo sin cajón (chico).
- **A4-03 · Trabajo de más dentro de una petición** (`RegistroCaja.cs:547`, `CatalogoEnMemoria.cs:265`):
  - el resumen de Telegram se calcula dentro del corte Z, sin nadie a quien mandarlo;
  - el alta rápida espera la recarga completa del catálogo;
  - no se corre `PRAGMA optimize`;
  - lo más vendido se arma en la primera búsqueda del día.
- **A4-04 · Herramientas de prueba** (`Guion.cs:292`):
  - `preparar-prueba --help` crea archivos en lugar de dar la ayuda;
  - `simular-cajas`, repetido sobre la misma base, sube precios sin tope.

### 2.4 Área 5 · El celular (app `886dea4` y servicio)

Rutas de la app relativas a `app/src/main/kotlin/mx/papeleriapos/android/`.

#### A5-01 · Crítico · Un ticket «en duda» se cobra dos veces (absorbe A5-O01)

- **Evidencia:** ejec y cód. **Verificado en la ola 3:** sigue crítico.
  - Pruebas JVM con el código real de la app.
  - El emulador, con Android matando la app.
  - Llamadas al servicio auditado.
- **Dónde:**
  - **App, el Id del ticket:**
    - vive solo en memoria (`EscanerViewModel.kt:110-111`); el del conteo, en cambio, sí se guarda (`:129-146`);
    - sale del contenido y en orden (`principal/Mandar.kt:60-72, 79-88`);
    - tocar un renglón lo sube arriba y cambia el orden (`lista/ListaLecturas.kt:85-90`).
  - **App, el mensaje:** dice «vuelve a tocar Cobrar: no se cobra dos veces» (`principal/Cobro.kt:243-260, 345-350`).
  - **POS:** la única defensa es que llegue el mismo Id (`src/PapeleriaPos.Servicio/ApiCobroDelCelular.cs:63-67`).
- **Cómo se dispara.** Un cobro del celular que quedó «en duda» y se vuelve a intentar. Los pasos van aparte, fuera del repositorio, hasta que se arregle.
- **Impacto.**
  - Una venta fantasma en el turno de la PC: el corte espera efectivo que nadie cobró, y el faltante cae en el cajero de la
    PC (A5-D1).
  - El inventario baja dos veces.
  - En el piloto, la venta va dos veces a eleventa.
  - El celular no avisa nada.
- **Arreglo (mediano).**
  - El Id se crea al empezar el ticket y se guarda en disco con él. Solo cambia al cobrarse o al vaciarse.
  - Después de un cobro «en duda», antes de usar otro Id se pregunta por el anterior: una ruta para buscar la venta por Id
    en el POS (chico).
  - Sin bloquear la venta (regla R-A1).
- **En `main`:** sigue. La app no cambió y el delta no tocó esas rutas del POS.

#### A5-02 · Alto · Cerrar «Cobrar» mientras cobra y seguir escaneando: al contestar se borra lo nuevo sin cobrarlo

- **Evidencia:** ejec (prueba JVM) y cód. **Verificado en la ola 3:** sigue alto.
  - Ajuste: sí hay un «deshacer» escondido, pero regresa el ticket completo, también lo cobrado.
- **Dónde:**
  - la × de la hoja siempre está activa (`principal/Hojas.kt:138-153`);
  - Atrás cierra también mientras cobra (`principal/PantallaPrincipal.kt:313`);
  - `cobrado()` vacía todo el ticket (`principal/Piso.kt:474-484`).
- **Cómo se dispara.** Cerrar la hoja «Cobrar» del celular mientras cobra. Los pasos van aparte, fuera del repositorio, hasta que se arregle.
- **Impacto:** el segundo producto sale de la tienda sin cobrarse y sin bajar del inventario.
- **Arreglo (chico):** mientras cobra, la × y Atrás no cierran. O, al contestar, se quitan solo los renglones cobrados.
- **En `main`:** sigue.

| ID | Gravedad | Evidencia | Dónde | Qué pasa | Arreglo (tamaño) | `main` |
|---|---|---|---|---|---|---|
| A5-03 | medio · verificado en la ola 3 | ejec | `principal/PantallaPrincipal.kt:586-592`; `principal/Piso.kt:462-468`; `principal/MandarConteo.kt:146-178` | Lo mismo que A5-02 en el conteo: cerrar «¿A qué caja va el conteo?» mientras manda y seguir contando borra lo nuevo al contestar. No sube a alto: no hay dinero ni existencias equivocadas y la pérdida se ve | Igual que A5-02 (chico) | sigue |
| A5-04 | medio | ejec | POS `ApiConteosDelCelular.cs:38, 378-381`; `ApiTicketsDelCelular.cs:18, 162-163` | Un conteo de más de 500 productos, o un ticket de más de 200, se rechaza y la app no lo parte | La app parte en listas de 500, o se sube el tope (chico; lo decide el dueño) | sigue |
| A5-05 | medio | ejec y cód | `caja/ConexionViewModel.kt:156`; `caja/ClienteCaja.kt:63-67` | No hay acuerdo de versiones entre la app y el servicio. Una versión incompatible fallaría sin decir por qué (se cruza con A12-07) | Que cada lado diga su versión y el otro avise si no la entiende (mediano) | sigue |
| A5-09 | medio | cód | `MainActivity.kt:119-130`; `rapido/EscaneoRapidoViewModel.kt:59`; `catalogo/FuenteDeProductos.kt:61-85` | El verificador de precios no dice de cuándo es su copia. El de la pantalla de bloqueo nunca la pone al día | «Precios de las HH:MM» y refrescar al abrir (chico) | sigue |
| A5-O02 | medio | ejec (emulador) | `escaner/src/main/kotlin/mx/papeleriapos/escaner/camara/Analizador.kt:589-595` | Al volver a la app, un código que sigue frente a la cámara se suma otra vez, en la venta y en el conteo. En el celular real: parte B | Recordar el último código aceptado a través de la pausa (chico) | sigue |
| A5-O04 | medio (sin verificar en la ola 3) | ejec (emulador) y cód | `src/PapeleriaPos.Servicio/ApiConteosDelCelular.cs:17-18` | Dos celulares cuentan el mismo producto y mandan dos listas sin aviso. Al aceptarlas, la segunda **reemplaza** a la primera, no la suma. Falta contrastarlo con las reglas del conteo antes de darlo por error | Avisar «este producto también viene en la lista de…» al revisar (chico) | sigue |

**Bajos, agrupados.**

- **A5-06 · En el piloto (solo efectivo) la app ofrece tarjeta y transferencia**, y solo se sabe al tocar «Cobrar»
  (`principal/HojaCobrar.kt:161-180`). Esconderlas (chico).
- **A5-07 · Una falla pasajera del Keystore borra el alta para siempre** y deja celulares huérfanos en el POS
  (`caja/LlaveCifrada.kt:35-47`). Reintentar antes de generar otra llave (chico).
- **A5-10 · Reconexión lenta:** sin aviso de cambio de red, tarda hasta 30 s en notarlo, y un cobro, hasta 33 s en fallar
  (`AndroidManifest.xml:18`, `caja/Conexion.kt:217-228`). Chico.
- **A5-11 · En hora pico, la copia completa se reescribe y el catálogo se rearma cada 30 s** (`caja/Conexion.kt:279-283`).
  Cambios parciales (chico).
- **A5-12 · Huecos en las pruebas de la app** (`ContraElPosTest.kt:211-214`). Ver «Huecos en pruebas».
- **A5-O05 · Mensajes:**
  - espera de 37 s antes de rendirse;
  - un diagnóstico que culpa a la IP cuando el servicio no contesta;
  - «serie )» vacía;
  - dos enlaces con el mismo nombre.
  - Arreglos chicos.

**Decisión, sin gravedad.** **A5-D1:** lo que cobra el celular sale a nombre del cajero del turno de la PC y no queda marcado
como del celular (`principal/Cobro.kt:244-247`; POS `ApiCobroDelCelular.cs:205-213`). Ver «Decisiones vigentes».

### 2.5 Área 6 · Seguridad y privacidad

#### A6-10 · Alto · Decisión vigente · Con la llave de cualquier caja, también la del celular, se toma la tienda sin ningún PIN

- **Evidencia:** ejec (con la llave del celular) y cód. **Verificado en la ola 3:** alto.
- **Dónde:**
  - el servicio reconoce a la **caja** por su llave y nada más (`src/PapeleriaPos.Servicio/SeguridadCajas.cs:35-58`);
  - al **usuario** lo dice la petición (`usuarioId`), y contra ese id se revisan los permisos
    (`src/PapeleriaPos.Datos/ServicioControl.cs:50-54, 212-219, 244-248`; `ApiUsuarios.cs:23-38`);
  - las fichas de entrada dan el id de cada usuario sin PIN (`ApiCaja.cs:67-76`).
- **Cómo se dispara:** las rutas que administran usuarios y permisos, con una llave de caja. Se ejecutó: la bitácora
  queda a nombre del dueño. Los pasos van aparte, fuera del repositorio, hasta que se arregle.
- **De dónde sale una llave:** ver A6-12, A6-13 y A5-07.
- **Regla:** R-C4. El dueño pospuso «pedir el PIN para administrar usuarios» (2026-10-15).
  - Lo nuevo: el alcance llega a toda ruta con `usuarioId`, no solo a usuarios y PIN.
  - En `main` crece con las rutas del central (AD-01, arreglado por el #324).
- **Arreglo.**
  - **De fondo (grande):** una sesión en el servicio. Al entrar con PIN, un token con vencimiento, atado a la caja; el
    `usuarioId` de la petición deja de contar.
  - **Lo mínimo (mediano):**
    - PIN de quien entró para usuarios y permisos, quitar un equipo, la calibración y enlazar el central, como ya hace
      restaurar;
    - la llave del celular, sin administración.
  - Arreglar A6-13 no basta: lo que la caja lee, esa cuenta de Windows lo lee.

| ID | Gravedad | Evidencia | Dónde | Qué pasa | Arreglo (tamaño) | `main` |
|---|---|---|---|---|---|---|
| A6-12 | medio · decisión (antes alto) · verificado en la ola 3 | cód | `src/PapeleriaPos.Servicio/appsettings.json:10`; `SeguridadCajas.cs:22, 35`; `LlavesDeCajas.cs:9`; app `res/xml/red_segura.xml:8` | Todo viaja en claro por la red de la tienda: la llave de cada caja, los PIN, el token y la copia. Quien ya está dentro tiene la llave por A6-13; lo que agrega es gente en la misma red. **Sube a alto si clientes o vecinos usan el mismo Wi-Fi** que las cajas y el celular (parte B, paso 2). Regla R-H6 | TLS con certificado fijado (grande). Ya: A6-11. Si el router ya lo permite, una red aparte para invitados (sin comprar nada) | **crece:** #304 manda por `http://` el código de enlace del central y toda la base a cualquier IP privada |
| A6-11 | medio | ejec | `ApiContingencia.cs:25-30`; `CopiaDeLaCaja.cs:40-60, 231-246` | El celular recibe los hashes de los PIN de todos los usuarios y los datos de los clientes | Copia del celular sin hashes ni clientes (chico) | sigue |
| A6-13 | medio | cód | `SeguridadCajas.cs:76-77`; `src/PapeleriaPos.Caja/MainWindow.xaml.cs:100, 117`; `instalacion/instalar-servicio.ps1:109-112` | En la PC de una caja, cualquier cuenta de Windows abre la llave de la caja (DPAPI de máquina) y lee la copia con los hashes | Llave por usuario de Windows y carpeta sin escritura para Usuarios (chico) | sigue |
| A6-14 | medio | ejec | `ImpresionesDelPos.cs:31-38`; `TareasDeFondo.cs:346-370` | La miniatura «quitada» a los 7 días sigue en las páginas libres de la base y pasa a los respaldos (`secure_delete` apagado) | Encender `secure_delete` o un `VACUUM` periódico (chico) | sigue |
| A6-15 | medio | cód | `TrabajoImpresion.cs:87`; `ExcelDeImpresiones.cs:243` | Los nombres de los documentos de los clientes se guardan para siempre y viajan al celular | Neutralizarlos a los 7 días, como la miniatura (chico) | sigue |
| A6-16 | medio | ejec | `src/PapeleriaPos.Servicio/JuntarDatosDelPiloto.cs:282-330` | El paquete de soporte se lleva nombres, teléfonos y notas de los clientes | Quitar clientes, proveedores y crédito del paquete (chico) | sigue |
| A6-18 | medio | cód | `IntentosPorAparato.cs:7-15, 44-49`; `Usuario.cs:31-32, 100-106` | El freno de PIN es por aparato (IP): se salta cambiando de IP, y quien lo intenta bloquea al dueño | Freno por cuenta y PIN más largo para quien administra (chico) | sigue |

**Bajos, agrupados.**

- **A6-17 · «Esta PC» se decide solo por la dirección 127.0.0.1** (`SeguridadCajas.cs:63-65, 79-87`). Un proxy o un túnel en
  la misma PC abriría todo a quien llegue por él. Hoy bajo; **alto en modo servidor**. Chico.
- **A6-19 · Seguridad y privacidad, menores:**
  - `/api/estado` sin llave dice la versión exacta y los nombres de las sucursales (`ApiCajas.cs:28-51`);
  - el usuario escrito al fallar el PIN queda en el registro (`IntentosPorAparato.cs:111-123`);
  - `/turnos/{id}/efectivo` no pide usuario (`ApiControl.cs:120-124`; va con A9-54);
  - el archivo de traspaso no va firmado (`ApiTraspasos.cs:49-53`);
  - lo impreso con la caja cerrada se queda en la cola de Windows (`AgenteImpresion.cs:197-200`; inf, parte B);
  - el PDF del plan B se queda en Descargas si la caja se cierra antes (`ArchivosDeTramites.cs:142-150`).

**Antes de que el servicio hable con algo fuera de la tienda.** En este orden:

1. Sesión en el servicio (A6-10).
2. TLS, o peticiones firmadas (A6-12).
3. Ninguna excepción por «esta PC» que dependa de la IP (A6-17).
4. Ningún hash de PIN fuera de la PC del servicio (A6-11, A6-13).
5. Freno de PIN por cuenta (A6-18).
6. Datos de clientes con plazo y fuera del paquete de soporte (A6-14, A6-15, A6-16).
7. La clave de Firebird fuera de variables de entorno que lee cualquier cuenta (pospuesto en el plan).
8. Con NetBird: comprobar que la regla del firewall «subred local» no abra el servicio a los demás equipos de NetBird.

**Revisado sin hallazgo.**

- Sin llave solo abren el estado, el alta y la identidad.
- Una caja solo opera su caja.
- Contra inyección:
  - SQL con parámetros;
  - órdenes con `ArgumentList`;
  - Blazor escapa el HTML;
  - las facturas CFDI se leen sin DTD;
  - JSON con tipos fijos.
- Sin CORS y con antifalsificación.
- PIN con PBKDF2 de 100 000 vueltas y sal propia.
- NuGetAudit sin avisos.

### 2.6 Delta: `main` `5b525b6f` (#304, central paso 5)

**Veredicto para una sucursal sin central: cambia algo, pero no la venta, el corte ni las migraciones.** Se comprobó
corriendo, en las dos versiones, en este orden:

1. arrancar;
2. turno;
3. venta en efectivo y con tarjeta;
4. corte Z a ciegas y corte del día;
5. abrir con `main` la base que usó `2a39a386`;
6. migrar una base con una migración pendiente;
7. `simular-cajas` con caída de red.

El resultado fue igual en las dos: mismo esquema (misma huella md5), ni un disparador ni una fila de la bandeja del central,
y el mismo registro. Lo que cambia es superficie nueva: una ruta que enciende el central (AD-01) y una tarjeta en
Configuración (AD-02).

#### AD-01 · Alto · Con la llave de cualquier caja y sin ningún PIN, la sucursal se enlaza con un «central» ajeno y le manda toda la base

- **Evidencia:** ejec (`main`, base ficticia, un central falso en la misma PC) y cód.
- **Dónde (en `main` `5b525b6f`):**
  - `src/PapeleriaPos.Servicio/Program.cs:397`: la ruta existe siempre, también con el central apagado;
  - `src/PapeleriaPos.Servicio/Central/ApiCentralDeLaTienda.cs:28-56, 88-94`: enlazar solo revisa que el `usuarioId`
    de la petición tenga «Configuración de la tienda», **sin PIN**. Restaurar sí pide PIN;
  - `:113-122`: con `http://` acepta cualquier IP privada, y con `https://`, **cualquier nombre**;
  - `SubidaAlCentral.cs:356-367`: la subida completa.
- **Cómo se dispara (ejecutado):**
  1. una llave de caja, también la del celular;
  2. el id de un usuario con «Configuración de la tienda», como el dueño (cómo se consigue sin PIN es parte de A6-10, que
     sigue abierto: esos pasos siguen fuera del repositorio);
  3. «enlazar» con una dirección propia y cualquier código;
  4. el equipo ajeno contesta con una llave inventada y la sucursal queda «enlazada».
  - En unos 20 s el servicio puso sus disparadores y subió **toda la base ficticia**: clientes; usuarios y permisos (sin
    PIN); cajas y bitácora; crédito y kardex; precios y su historial; proveedores; el historial de ventas.
  - Después, cada venta y cada corte nuevos llegaron al equipo ajeno segundos después.
  - En la bitácora queda «Enlazó la sucursal…» **a nombre del dueño**. En la caja, nada.
- **Estado (2026-12-05): arreglado por el #324** (en `main` desde el 2026-12-03). Enlazar pide el PIN de quien enlaza, solo
  desde la PC del servicio y nunca con la llave del celular; `http://` solo en la red de NetBird (y en la misma PC), y
  `https://` con la validación normal del certificado (decisión del dueño, 2026-12-03); al enlazar o cambiar la dirección
  sale un aviso en el «!»; y con el central apagado de fábrica la ruta y la tarjeta no existen. Ninguna versión con esta
  ruta se instaló en la tienda, así que sus pasos vuelven al informe al fusionarse el arreglo.
- **Impacto:** fuga continua y callada de todo el negocio y de los clientes a un equipo ajeno, desde una sucursal con el
  central apagado de fábrica. El destino puede estar en la red de la tienda (`http://`) o en internet (`https://`). Contradice
  «solo NetBird» (decisión del dueño, 2026-11-30).
- **Arreglo (chico):**
  1. pedir el PIN de quien enlaza;
  2. enlazar solo desde la PC del servicio, nunca con la llave del celular;
  3. `http://` solo en la red de NetBird, y `https://` solo si el dueño lo decide;
  4. un aviso en el «!» de todas las cajas al enlazar o cambiar la dirección;
  5. un ajuste de la PC, apagado de fábrica, para que la ruta no exista sin central. Cierra también AD-02.
  - Una prueba para cada caso: sin PIN, rechazado; con la llave del celular, rechazado.
- **Duplicados:** es consecuencia de A6-10 y A6-12, pero con su propia ruta y su propio arreglo: lleva ID propio.

| ID | Gravedad | Evidencia | Dónde (`main`) | Qué pasa | Arreglo (tamaño) |
|---|---|---|---|---|---|
| AD-02 | bajo | cód y ejec | `src/PapeleriaPos.Interfaz/Componentes/Configuracion.razor:881-898` | La tarjeta «Central» sale en toda sucursal, con un formulario para enlazar a una dirección escrita a mano, aunque no exista central. Es la puerta de AD-01 en la pantalla | Esconderla hasta que la PC tenga el central habilitado (chico). **Arreglado por el #324** (2026-12-03): con el central apagado de fábrica la tarjeta no sale |

**Hallazgos cuyos archivos cambiaron en `main`.** Ninguno se arregló. Las líneas nuevas van en el apéndice C.

### 2.7 Área 8 · Impresiones

#### A8-03 · Alto, por confirmar en la tienda (no concluyente) · Una impresión que tarda en salir se verifica como incompleta

- **Evidencia:**
  - ejec: la lógica corrida sobre el módulo del commit auditado;
  - cód;
  - lo que falta, solo la impresora real (inf).
- **Dónde:**
  - la medición cierra en la primera lectura del contador pasados 30 s sin movimiento, aunque la impresora pida papel
    (`src/Impresiones/PapeleriaPos.Impresiones/Medicion/PageAuditor.cs:53-54, 77-99`);
  - la vigilancia viene prendida de fábrica (`VigilanciaImpresora.cs:52`, `AgenteImpresion.cs:168, 176`).
- **Cómo se dispara:** una impresión que Windows da por impresa antes de que el contador de la impresora se mueva.
  Los pasos van aparte, fuera del repositorio, hasta que se arregle.
- **Lo que falta saber:** si la impresora de inyección acepta el trabajo sin papel y retoma lo que falta al rellenarla.
- **Impacto si se confirma:**
  - la caja propone cobrar menos de lo que salió;
  - lo demás aparece como «Copias o celular»;
  - se discute con el cliente.
- **Arreglo (mediano):** no cerrar la medición mientras la impresora reporte falta de papel, o mientras el contador no haya
  empezado. Esperar el primer movimiento con un límite más largo.
- **Parte B:** paso 4 (sin papel antes de empezar y a la mitad).
- **En `main`:** sigue.

| ID | Gravedad | Evidencia | Dónde | Qué pasa | Arreglo (tamaño) | `main` |
|---|---|---|---|---|---|---|
| A8-02 | medio · decisión (antes alto) · verificado en la ola 3 | ejec | `src/Impresiones/PapeleriaPos.Impresiones.Datos/RegistroServiciosDeImpresion.cs:21-59`; `TrabajoImpresion.cs:264, 281-292` | «S» (cobrar como servicio) acepta cualquier monto, también debajo del costo, sin permiso ni bitácora. El dueño decidió el 2026-11-29 (punto 8) que «S» se queda como está. El cuadro enseña lo que costó imprimirlas, y el corte del día enseña la utilidad a quien tiene «Ver costos» | Piso «nunca debajo del costo» en «S», como en Ctrl+E, y un renglón de bitácora sin el costo. Sin permiso nuevo (chico; lo decide el dueño) | sigue |
| A8-01 | medio | ejec | `src/Impresiones/PapeleriaPos.Impresiones.Datos/RegistroImpresiones.cs:220-226`; `RegistroServiciosDeImpresion.cs:35-57`; `RegistroCotizaciones.cs:240-246` | Marcar «no vendida» o «servicio» no revisa si otra caja la acaba de cobrar (2 y 3 de 60 intentos) | Revisar dentro del mismo candado del cobro (chico) | sigue |
| A8-04 | medio | cód | `ServicioImpresora.cs:615-629`; `CostSettings.cs:397`; `CostosDeImpresora.cs:87` | La calibración mezcla toda la historia: no sigue el desgaste ni separa limpiezas ni cartuchos | Calibrar por ventana de tiempo o por cartucho (mediano) | sigue |
| A8-05 | medio | cód | `ConfiguracionImpresora.razor:994-1018`; `CostCalculator.cs:135, 165, 434-448` | El costo del papel en la Configuración no sigue al costo del inventario | Tomarlo del inventario (chico) | sigue |

**Bajos, agrupados.**

- **A8-07 · «Impresiones por período» y el corte no dan el mismo «Impresiones»,** y el reporte no dice por qué
  (`ReporteImpresionesPorPeriodo.cs:64-67, 196-212`; `RegistroCorteDelDia.cs:185`). Explicar la diferencia (chico).
- **A8-06 · Menores** (`Contratos.cs:904-905`, `RegistroImpresiones.cs:232`):
  - un texto viejo del piloto en el reporte;
  - «solo lo que salió» con los costos de la sucursal y no los del trabajo;
  - las lecturas de la impresora no se podan nunca;
  - las colas extra sin «Conservar documentos impresos».

### 2.8 Área 9 · Control interno, merma y cuadre

#### A9-01 · Alto · La bandeja «sin conexión» no revisa permisos ni PIN, ni que la caja de verdad estuviera sin conexión

- **Evidencia:** ejec y cód. **Verificado en la ola 3:** alto.
- **Dónde:**
  - `src/PapeleriaPos.Servicio/ApiContingencia.cs:45-128`: guarda lo que llega por la bandeja sin revisar permisos;
  - compárese con el cobro en línea, que sí revisa (`ApiCaja.cs:629-634`, `RegistroCaja.cs:271-288`).
- **Cómo se dispara:** lo que entra por la bandeja: ventas, salidas de efectivo, cortes y turnos. Los pasos van aparte, fuera del repositorio, hasta que se arregle.
- **Impacto:** sale dinero sin permiso ni rastro, y el corte se puede arreglar. No lo cubre R-C4: aquí se salta el permiso
  aunque el usuario sea el verdadero. Por eso sigue abierto aunque se haga la sesión de A6-10.
- **Arreglo (mediano):**
  - la bandeja revisa con la copia de permisos del servicio (la línea ya trae el precio original);
  - lo que no pasa entra «por revisar» y se ve en el corte del día;
  - la bandeja no abre turnos de un celular.
  - El latido como prueba de «estaba sin conexión» es débil y da falsos positivos: no basta.
- **En `main`:** sigue.

#### A9-51b · Alto · Una venta pagada con transferencia rechazada o sin verificar se devuelve en efectivo (extensión de 13 a)

- **Evidencia:** ejec (ola 3) y cód. **Verificado en la ola 3:** alto.
- **Dónde:**
  - la devolución no mira si la transferencia se verificó (`src/PapeleriaPos.Datos/RegistroDevoluciones.cs:128-228`);
  - la ventana de devolver no enseña la forma de pago y dice «El reembolso sale en efectivo» (`DevolverCancelar.razor`).
- **Cómo se dispara:** la devolución de una venta cobrada por transferencia que se rechazó o no se ha verificado.
  Los pasos van aparte, fuera del repositorio, hasta que se arregle.
- **Impacto:**
  - Sale efectivo por dinero que nunca entró.
  - No hace falta un cómplice dentro de la tienda.
  - Al cajero no se le dice.
  - Hoy en la tienda no se alcanza, porque el piloto solo cobra en efectivo (R-A10). Sí se alcanza sin eleventa (E3), que
    está en el alcance.
- **Arreglo (chico):**
  - rechazada: no se devuelve en efectivo;
  - por verificar: con la autorización de quien verifica transferencias, o esperar a verificarla.
- **En `main`:** sigue.

| ID | Gravedad | Evidencia | Dónde | Qué pasa | Arreglo (tamaño) | `main` |
|---|---|---|---|---|---|---|
| A9-02 | medio · verificado en la ola 3 | ejec | `ApiContingencia.cs:110-114`; `ServicioControl.cs:168-184` | La bitácora acepta por la bandeja renglones inventados (quién, quién autorizó, la fecha) que la consulta no distingue. Un «Cerró el día» falso a nombre del dueño, con la hora después del último turno, deja el día cerrado por él | La bandeja no acepta renglones de administración; lo subido se marca «subido sin conexión» (chico) | sigue |
| A9-03 | medio | ejec | `RegistroCaja.cs:328-330` (el celular sí revisa: `ApiCobroDelCelular.cs:89-92`) | «Artículo común» solo lo revisa la pantalla de la PC. El cobro de la caja no lo revisa, y en «Con autorización» pasa como «Puede» | Revisarlo en el servicio (chico) | sigue |
| A9-04 | medio | ejec | `AjustesMermas.razor:11-12`; `ServicioControl.cs:98-99`; `Permisos.cs:449` | La autorización de una merma o de un ajuste viaja sin monto: el límite de quien autoriza no cuenta | Mandar el monto con la autorización (chico) | sigue |
| A9-05 | medio | ejec | `UsuariosYPermisos.razor:185-190`; `RegistroUsuarios.cs:54-58` | «Con autorización» se ofrece en 22 permisos que no tienen ventana para autorizar. Según el permiso, vale «Puede», «No» o, en «Quitar un producto», quita la línea sin pedir nada y sin rastro | Ofrecerlo solo en los 11 que tienen ventana; los demás, Puede o No (chico) | sigue |
| A9-06 | medio | cód e inf | `src/PapeleriaPos.Caja/MainWindow.xaml.cs:58-68`; `instalacion/instalar-caja.ps1:71` | Sin conexión, la caja 2 decide con su copia local (permisos, hashes, la bandeja), en una carpeta que cualquier usuario de Windows puede modificar | Carpeta sin escritura para Usuarios y copia firmada (mediano) | sigue |
| A9-50 | medio (antes alto) · verificado en la ola 3 · absorbe A3-52 y A13-56 | ejec | `src/PapeleriaPos.Datos/AlertasTelegram.cs:56-72, 282-414`; `RegistroCaja.cs:547, 802-817`; `RegistroCompras.cs:654-684` | Lo único que junta el día solo va a Telegram, que está en pausa y sin bot: descuentos, tickets eliminados, renglones quitados, devoluciones, mermas, conteos, impresiones no vendidas, ventas que llegaron después del corte, lo que no se pudo subir y los avisos de compras. El corte del día, que es lo que se mira cada noche, no lo trae. El dueño sí lo puede buscar a mano en la bitácora, en Movimientos y en Reportes | Un bloque «Para revisar hoy» en el corte del día, por cajero, y esos avisos en el «!» de la caja, sin Telegram (chico a mediano) | sigue |
| A9-51 | medio · verificado en la ola 3 | ejec | `src/PapeleriaPos.Datos/RegistroDevoluciones.cs:148`; `PermisosDeRoles.cs:24, 26` | La devolución en partes salta el tope del cajero y la autorización de cancelar: cancelar da 403 y devolver todo da 403, pero pieza por pieza pasa, cada una dentro del tope. Aparte, la devolución en efectivo de una transferencia que **sí llegó** es la decisión del 2026-10-03 («en efectivo»): se reconsidera, no es error | El tope cuenta lo ya devuelto del mismo ticket (chico) | sigue |
| A9-52 | medio | cód | `src/Impresiones/PapeleriaPos.Impresiones.Servicio/ApiImpresiones.cs:111-115`; `RegistroImpresiones.cs:220-226` | «No vendida» no pide permiso ni deja bitácora: una impresión cobrada por fuera desaparece | Renglón en la bitácora y en «Para revisar hoy» (chico) | sigue |
| A9-53 | medio | cód | `src/PapeleriaPos.Datos/RegistroConteoCiclico.cs:33-68`; `PermisosDeRoles.cs:63` | El conteo del día se aplica al instante, y lo puede hacer el mismo que se llevó la mercancía | Dejarlo, pero a la vista en el corte del día con quién contó, y rotarlo por procedimiento (chico) | sigue |
| A9-54 | medio | ejec | `PantallaVenta.razor:611-616`; `ApiControl.cs:120-124` | Con límite de efectivo, la franja de retiro le dice al cajero cuánto debería haber: rompe el corte a ciegas | «Haz un retiro», sin el monto (chico) | sigue |
| A9-56 | medio | cód e inf | `src/PapeleriaPos.Servicio/LecturaEleventa.cs:40-60`; `RegistroCorteDelDia.cs:83-90` | Lo cobrado directo en eleventa no entra a ningún corte del POS. Pesa si en la sucursal 2 todavía se cobra en eleventa (parte B) | Punto 3 del puente (sección 8), o un renglón «cobrado en eleventa» en el corte del día (mediano) | sigue |

**Bajos, agrupados.**

- **A9-07 · Lo esperado del turno también sale por `/turnos/{id}/resumen`, sin preguntar quién** (`ApiContingencia.cs:34-35`).
  Va con A9-54.
- **A9-08 · «Reimprimir», puesto en «No», se salta** con «no salió de la impresora» más «primera impresión»
  (`ApiCaja.cs:385-389`, `RegistroCaja.cs:626-702`).
- **A9-09 · Permisos mal agrupados:**
  - «Al cobrar: no imprimirlo» (en «Configurar el ticket», que tiene el encargado) deja sin ticket a todos, aunque «Cobrar
    sin imprimir» sea solo del dueño;
  - el desglose de impresiones cuelga de la bitácora;
  - una ruta vieja de ventas del día sigue viva sin uso.
- **A9-10 · Nada impide reescribir la bitácora o los cortes:** la autorización no queda ligada a quien la pidió, a su caja
  ni a su ticket, y no hay cadena de huellas. Pesa más si la cuenta de Windows de la caja es administradora (parte B).
- **A9-55 · El reporte por cajero resta la devolución a quien vendió, no a quien devolvió** (`ReportesDeVentas.cs:393-399`).
- **A9-57 · Lo demás del cuadre:**
  - salidas de efectivo sin tope;
  - la bitácora sin filtro por acción ni por persona;
  - quitar un renglón deja rastro solo si el servicio contesta;
  - sin conexión no se revisa «debajo del costo»;
  - «Agregar inventario» no se compara con nada;
  - se puede cambiar un precio del catálogo para cobrar y regresarlo después (queda en la bitácora).
- **A9-D50 · Decisión R-B4:** no se pide el PIN otra vez tras unos minutos; un faltante cae en quien dejó la sesión abierta
  (`RegistroCaja.cs:37-62`). Por procedimiento: cada quien entra con su PIN (Ctrl+U).

### 2.9 Área 11 · eleventa y el puente

| ID | Gravedad | Evidencia | Dónde | Qué pasa | Arreglo (tamaño) | `main` |
|---|---|---|---|---|---|---|
| A11-01 | medio | cód (uso: ejec sobre la copia de la matriz) | `src/PapeleriaPos.Eleventa/EnvioEleventa.cs:735-743`; `EnvioEleventa.Recepciones.cs:290-292` | eleventa no deja existencias negativas (la opción está apagada y nunca pasó). El puente sí las escribe: la venta del POS resta sin piso. Qué hace eleventa después con un negativo: por observar | Aviso en el POS de lo que quedó negativo (punto 2 del puente, chico) | sigue |
| A11-02 | medio | cód | `RegistroSugerido.cs:213-233`; `ImportadorEleventa.cs:231` | El sugerido de compra dice que incluye el historial de eleventa, pero lo vendido en eleventa después de la importación nunca entra: pide de menos | Punto 3 del puente (mediano) o decirlo en la pantalla (chico) | sigue |
| A11-03 | medio · decisión | cód | `SincronizacionEleventa.cs:484-485` | Con el POS mandando (E2), el mayoreo F11 y el costo cambiados en eleventa no se comparan ni se avisan: dos cajas pueden cobrar distinto el mayoreo | Aviso persistente de lo cambiado en eleventa (punto 1 del puente, chico) | sigue |
| A11-50 | medio · verificado en la ola 3 | ejec | `src/PapeleriaPos.Eleventa/DevolucionesConEleventa.cs:454-464`; `LecturaEleventa.cs:521` | La consulta de «tickets de la vuelta» crece con el cuadrado de lo «por revisar»: 6.5 s con un año y 660 por revisar. Mientras tanto detiene la bandeja; el cobro no espera | Leer antes la lista de los que esperan: 5 ms medido (chico) | sigue |
| A11-51 | medio | ejec | `EnvioEleventa.cs:526-529`; `TurnoPropioEnEleventa.cs:47`; `TurnoViejoDeEleventa.cs:74-81` | Restaurar un respaldo del POS con turno propio atora el puente el resto del día | Reconocer el turno restaurado y seguir (chico) | sigue |
| A11-52 | medio | cód | `src/PapeleriaPos.Servicio/EnvioVentasEleventa.cs:68, 90, 97`; `LecturaEleventa.cs:38` | Apagar «Escribir» con algo en la bandeja lo deja sin mandar para siempre, sin aviso | Avisar y ofrecer esperar a que se vacíe (chico) | sigue |
| A11-53 | medio | cód | `src/PapeleriaPos.Servicio/ApiConfiguracion.cs:236-250` | Apagar «el POS manda» descarta lo pendiente sin ofrecer esperar, contra lo que pidió el dueño (P2 de la compuerta) | Ofrecer esperar (chico) | sigue |
| A11-54 | medio | cód | `src/PapeleriaPos.Eleventa/LectorEleventa.cs:287-322` | No se revisa la versión de eleventa: una actualización que cambie tablas y el puente seguiría escribiendo | Leer la versión y no escribir si no es una probada (chico) | sigue |
| A11-55 | medio | cód | `SincronizacionEleventa.cs:787-788`; `EnvioEleventa.cs:742` | Un conteo a mano en eleventa, mientras el POS tiene algo sin llegar, se cuenta dos veces | Esperar a vaciar la bandeja antes de tomar la existencia de un conteo (mediano) | sigue |
| A11-56 | medio | cód | `RestauracionDeEleventa.cs:84-190` | No hay cuadre de punta a punta: nadie compara las ventas del POS con lo que eleventa tiene | Un renglón «cuadre con eleventa» en el corte (mediano) | sigue |

**Bajos, agrupados.**

- **A11-04 · Lo que se devuelve en eleventa de un ticket del POS de más de 31 días no llega al POS**
  (`DevolucionesConEleventa.cs:100`).
- **A11-57 · La hora de la PC del POS nunca se compara con la de eleventa** (`EnvioEleventa.cs:294-295, 543-551`).
- **A11-58 · Bandeja y lectura después de meses:**
  - la pantalla de la bandeja solo enseña los 100 más viejos;
  - el historial crece unos 14 MB por año y no se purga;
  - dos consultas de eleventa crecen sin índice;
  - la caja del puente borrada en eleventa no se detecta;
  - la huella de restauración no se revisa con el puente solo leyendo, y no incluye los contadores del catálogo.

### 2.10 Área 12 · Instalación, actualizaciones, respaldos y recuperación

#### A12-02 · Alto · Un apagón a media migración deja la base sin arrancar nunca más

- **Evidencia:** ejec. **Verificado en la ola 3:** alto.
  - Ola 2: 3 de 14 cortes con `kill -9`.
  - Ola 3: 2 de 17 más.
- **Dónde:** `src/PapeleriaPos.Datos/BaseDeDatos.cs:40-46`; migra en `:44`, y en `main` en `:40-56`.
- **Cómo se dispara:** un corte de luz durante la migración del primer arranque después de actualizar. Los pasos van aparte, fuera del repositorio, hasta que se arregle.
- **Impacto:** la caja principal no vende hasta que alguien restaure a mano.
- **Arreglo (mediano):** un respaldo justo antes de migrar; si la migración falla, restaurarlo y avisar. Sin depender del
  texto del error.
- **En `main`:** sigue. El arreglo va antes de leer los disparadores del central y no choca con #304.

#### A12-03 · Alto · Un apagón a media actualización deja el servicio deshabilitado, y el instalador dice «quedó instalada»

- **Evidencia:** cód. **Verificado en la ola 3:** alto.
- **Dónde:**
  - `instalacion/actualizar.ps1:720` deshabilita el servicio y `:773` lo rehabilita;
  - el `finally` (`:799-806`) no corre en un apagón;
  - `:627-633`;
  - `instalacion/instalar-pc.ps1:1502, 1685-1704`;
  - `papeleria-pos.iss:3059-3066`.
- **Cómo se dispara:** un corte de luz a media actualización. Volver a correr el instalador no lo arregla. Los pasos van aparte, fuera del repositorio, hasta que se arregle.
- **Impacto:** la caja principal queda sin servicio y el mensaje dice que todo quedó bien.
- **Arreglo (chico):** si el servicio está deshabilitado y la versión instalada es la nueva, rehabilitarlo y decirlo en
  grande. La mudanza ya lo resuelve así (`instalar-pc.ps1:678-690`).
- **Parte B:** en el CI de Windows, en una rama desechable, cuando #315 lo permita.
- **En `main`:** sigue.

#### A12-04 · Alto · Los respaldos están en el mismo disco que la base, y la caja promete uno fuera de la tienda

- **Evidencia:** cód y documentos. **Verificado en la ola 3:** alto.
- **Dónde:**
  - `src/PapeleriaPos.Servicio/TareasDeFondo.cs:68-72, 74-79`;
  - `instalacion/instalar-servicio.ps1:13`;
  - el chip «Sin internet» dice «el respaldo fuera de la tienda espera a que vuelva» (`EstadoCaja.razor:146`).
- **Lo que dice el plan:** «falta (chico)» y «antes del piloto: respaldo cifrado fuera», sin marcar.
- **Impacto:** si se daña el disco o se pierde la PC, se pierden la base y todos sus respaldos a la vez. La caja hace creer
  que hay otra copia.
- **Arreglo (chico):**
  - una segunda carpeta de respaldo, en otra PC de la tienda o en una USB si ya hay una, con aviso si no se copió;
  - quitar la promesa del chip.
  - El central daría una réplica fuera de la tienda cuando se encienda, pero no un respaldo con historia.
- **En `main`:** sigue.

| ID | Gravedad | Evidencia | Dónde | Qué pasa | Arreglo (tamaño) | `main` |
|---|---|---|---|---|---|---|
| A12-01 | medio (antes alto) · verificado en la ola 3 | ejec (GitHub simulado) y cód | `src/PapeleriaPos.Interfaz/ActualizacionPrueba.cs:99-117, 224-234` | El actualizador de la caja no comprueba que el instalador venga de una corrida del propio repositorio. Los pasos van aparte, fuera del repositorio, hasta que se arregle. El riesgo bajó a medio porque los dos repositorios ya piden aprobación para toda corrida de alguien de fuera (aplicado el 2026-12-03) | Aceptar solo corridas por push o a mano del propio repositorio (chico) | sigue (mitigado) |
| A12-05 | medio | ejec | `src/PapeleriaPos.Datos/BaseDeDatos.cs:146`; `RestauracionDeRespaldos.cs:466, 668` | Una versión más vieja arranca sobre una base de una más nueva, sin avisar | No arrancar y avisar si la base trae migraciones desconocidas (chico) | sigue |
| A12-06 | medio | ejec | `TareasDeFondo.cs:346-353`; `ApiCaja.cs:153` | Restaurar regresa hasta un día y no hay cómo rescatar lo de después | Respaldo cada hora en horario, y una herramienta de rescate (mediano) | sigue |
| A12-07 | medio | cód | `Configuracion.razor:274, 1938`; `Transporte.cs:69, 216` | Caja 2 y principal en versiones distintas: nada lo dice a la vista (se cruza con A5-05) | Chip ámbar «versión distinta» (chico) | sigue |
| A12-08 | medio | cód | `Configuracion.razor:893-901`; `ActualizacionPrueba.razor:36-43`; `src/PapeleriaPos.Caja/EquipoPrueba.cs:18-46` | La pantalla de actualización no pide permiso, y pide un token de GitHub con escritura | Solo quien tiene «Configuración de la tienda», y token de solo lectura (chico) | sigue |

**Bajos, agrupados.** **A12-09** (`Program.cs:123`, `Respaldos.cs:36-38`, `ActualizacionPrueba.razor:28`):

- a. sin tope de espacio para los respaldos;
- b. las carpetas «antes de restaurar» y «antes de mudar» no se borran nunca;
- c. los respaldos quedan en modo WAL;
- d. una base dañada sin apagón no se revisa al arrancar;
- e. la pantalla dice «el repositorio es privado»;
- f. la lista solo mira las últimas 30 corridas;
- g. el paquete de soporte no junta todo lo que hace falta.

**Comprobado sin hallazgo:**

- el respaldo diario (138 ms) pasa `integrity_check`;
- restaurar tarda ~1.1 s y aguantó 26 de 26 apagones;
- los folios siguen después de restaurar, sin repetirse;
- una base dañada no borra respaldos buenos y avisa al dueño;
- los 11 guiones de instalación no tienen avisos de compatibilidad con PowerShell 5.1;
- 157 de 157 pruebas filtradas de respaldo y restauración pasan con Firebird.

### 2.11 Área 13 · El dinero de punta a punta, compras y facturas

| ID | Gravedad | Evidencia | Dónde | Qué pasa | Arreglo (tamaño) | `main` |
|---|---|---|---|---|---|---|
| A13-01 | medio | ejec | `src/PapeleriaPos.Interfaz/Componentes/VerificarTransferencias.razor:16`; `RegistroCredito.cs:45-49` | Las transferencias por verificar de más de 30 días desaparecen de la lista y ya no se pueden verificar | Nunca quitarlas mientras sigan por verificar, y avisar a los 2 días (chico) | sigue |
| A13-02 | medio · decisión | ejec | `src/PapeleriaPos.Nucleo/Ventas/Devolucion.cs:198` | La devolución parcial de una promoción (3×2) o del mayoreo regresa en proporción: el cliente se queda con lo demás al precio de promoción | Recalcular en las promociones y dejar el mayoreo como eleventa (mediano; lo decide el dueño) | sigue |
| A13-50 | medio | ejec | `src/PapeleriaPos.Datos/RegistroCompras.cs:586-593`; `CompraAbierta.razor:155, 477` | La misma compra a ciegas cerrada dos veces a la vez (doble Enter) entra dos veces al kardex | Cerrar con candado e Id (chico) | sigue |
| A13-51 | medio | ejec | `src/PapeleriaPos.Datos/Documentos/LectorCfdi.cs:31-76`; `RegistroFacturas.cs:100-110` | Una factura que sustituye a otra ya recibida se recibe otra vez | Reconocer la relación de sustitución y avisar (chico) | sigue |
| A13-52 | medio · verificado en la ola 3 | ejec | `RegistroCompras.cs:537-558`; `ComparacionCompra.cs:46-49`; `RegistroFacturas.cs:396-406` | Si el proveedor factura cajas con el código de barras de la pieza, el costo por pieza sale de 1 a 12 veces el real | Preguntar el contenido cuando el código es de pieza y la cantidad o el precio no cuadran (mediano) | sigue |
| A13-53 | medio | ejec | `src/PapeleriaPos.Datos/Documentos/LectorNotaPdf.cs:20-22`; `RegistroCompras.cs:764-799` | En la nota PDF, lo que no se lee se reparte en lo demás, y un «total de piezas» toma el lugar del total | Avisar lo no leído en vez de repartirlo (chico) | sigue |

**Bajos, agrupados.**

- **A13-03 · Una transferencia se verifica y se rechaza a la vez** (`RegistroCaja.cs:704-723`).
- **A13-04 · «Abrir paquete» sin Id:** un segundo intento abre otra vez (`RegistroAperturas.cs:20-55`).
- **A13-05 · Cuadre de lo fiado y de las transferencias** (`Corte.cs:140-151`):
  - el abono por transferencia rechazado sigue en el corte del turno;
  - la rechazada cuenta en el día de la venta, no en el día en que se rechazó;
  - «lo fiado» no baja con una devolución completa;
  - «Rechazar» no pide confirmación.
- **A13-54 · Lo que entró a costo 0, por no saber el costo, se promedia con lo que entra después** (`Kardex.cs:79-86`).
- **A13-55 · Tres «Efectivo» distintos para el mismo día, y «Venta de hoy» no suma** (`CorteCaja.razor:505-508`).
- **A13-57 · Compras y facturas, menores:**
  - un falso «revisa los costos» por el flete o las retenciones;
  - dos facturas cargadas a la vez dan 500;
  - la devolución «dañada» de otro mes sale a su costo viejo;
  - los abonos con tarjeta se revuelven en el corte del día;
  - el flete no entra al costo (decisión «por revisar»).

### 2.12 Ola 0 · Reglas y documentos

| ID | Gravedad | Evidencia | Dónde | Qué pasa | Arreglo (tamaño) | `main` |
|---|---|---|---|---|---|---|
| A0-01 | medio | cód | `src/PapeleriaPos.Servicio/ApiConfiguracion.cs:224-246` | «El POS manda en el catálogo» se puede prender sin «Recibir mercancía en el POS», aunque la regla dice que van juntos (R-F3) | Pedir el segundo antes del primero, o prenderlos juntos (chico) | sigue |
| A0-03 | medio | documentos | `docs/guia-sucursal-2.md:289-308` contra `LecturaEleventa.cs:47, 50-57` | La guía de la sucursal 2 manda escribir en el turno compartido, que el propio código describe como roto. La regla es el turno propio (R-D6) | Corregir la guía (chico) | sigue |
| A0-02 | bajo | cód | `RegistroAgregarInventario.cs:233-239`; `RegistroCatalogo.cs:491-505`; `ApiControl.cs:133-139` | La bitácora enseña montos de costo a quien no tiene «Ver costos». El dueño pidió ocultarlos (P4 de la compuerta) | Ocultar los montos sin «Ver costos» (chico) | sigue |

### Decisiones vigentes a reconsiderar

No son errores: el código hace lo que se decidió. Se presentan porque la auditoría encontró un riesgo que quizá no se vio al
decidir.

| Decisión (fuente) | Hallazgo | Riesgo que se vio | Recomendación |
|---|---|---|---|
| El servicio confía en el `usuarioId` que manda la caja (R-C4; «no por ahora», 2026-10-15) | A6-10, AD-01 | Una llave basta para cambiar PIN, darse permisos o enlazar un central ajeno | Lo mínimo ya; la sesión, antes del central |
| HTTP en la red de la tienda (R-H6) | A6-12 | Llaves, PIN y la copia en claro por el Wi-Fi | Solo si el Wi-Fi no lo usan clientes; TLS antes del central |
| La principal no lleva letra (R-D4) y sin conexión sigue el consecutivo | A3-53 | El folio impreso abre la venta de otra caja | Una letra solo para lo que la principal cobra sin conexión |
| Devoluciones «en efectivo» (dueño, 2026-10-03) | A9-51, A9-51b | Efectivo por una transferencia rechazada o sin verificar | Lo pagado por transferencia que sí llegó, por el mismo medio; rechazada, nunca en efectivo |
| «S» se queda como está (dueño, 2026-11-29, punto 8) | A8-02 | Cobrar una impresión debajo del costo, sin rastro | Piso de costo y un renglón de bitácora, sin permiso nuevo |
| La devolución parcial regresa en proporción | A13-02 | Lo que se queda conserva el precio de promoción | Recalcular las promociones; el mayoreo, como eleventa |
| Con el POS mandando, lo cambiado en eleventa no se concilia (R-F2) | A11-03 | Dos cajas cobran distinto el mayoreo | Al menos un aviso persistente |
| «En el CI no hay Firebird» | A3-01 | Lo que el puente escribe en eleventa nunca se prueba en un PR | Firebird 2.5 en un contenedor del CI |
| No se pide el PIN otra vez tras unos minutos (R-B4) | A9-D50 | El faltante cae en quien dejó la sesión abierta | Dejarlo; procedimiento: cada quien entra con su PIN |
| Lo del celular sale a nombre del cajero de la PC | A5-D1 | El faltante de un cobro del celular cae en otro | Marcar la venta con el celular de origen |
| Lector por puerto: «no se usa y se anota» (plan, decidido sin el dueño el 2026-10-17) | A1-01 | Lo escaneado se pierde y nadie se entera | Además, avisar al volver a la caja |
| Con la base dañada no se detiene la venta (entrega 10) | A12-06 | Lo vendido después se pierde al restaurar | Seguir vendiendo, con un respaldo «de rescate» cada hora |
| Textos que ofrecen Telegram con Telegram en pausa (`AutorizarAccion.razor:52, 69`; `CerrarElDia.razor:42`) | ola 0 | Prometen avisos que no llegan | Quitarlos mientras siga en pausa |
| La clave de Firebird en una variable de entorno del servicio (R-F8, pospuesto) | ola 0, área 6 | La lee cualquier cuenta de la PC | Sacarla antes del central |
| Existencia negativa en eleventa al recibir (R-E4) | ola 0 | Por revisar hasta observar F4 | Observarlo en la parte B, con el eleventa de ensayo |
| El flete no entra al costo («por revisar») | A13-57 | El costo queda abajo del real | Lo decide el dueño |
| Meta de memoria del servicio (menos de 300 MB; no es regla) | A4-01 | No se cumple | Fijarla con lo que mida la tienda |

### Documentos desactualizados o contradictorios

De la ola 0, más lo que encontraron las otras áreas. No se editan en este PR.

**POS.**

1. **`docs/plan.md`:**
   - Control Print sigue «en uso». Se desinstaló el 2026-11-30.
   - El central aparece «pospuesto». Los pasos 1 a 5 ya están en `main`.
   - Las secciones del «día D» (conteo físico de arranque, importación final, apagar el puente al final) contradicen el
     «poco a poco» del mismo plan.
   - Dice que los departamentos «solo llegan de eleventa». Ya se crean en el POS (#177).
   - Dice que los servicios van todos en «Impresiones». Se corrigió el 2026-12-02 (#310).
   - Las devoluciones aparecen «por decidir». Ya se aplicó (P3).
   - Ctrl+E debajo del costo: superado.
   - El respaldo fuera de la tienda sigue sin marcar (A12-04).
2. **`docs/caja-y-control.md`:**
   - ticket con QR (l. 82);
   - corte ciego sin PIN (l. 89-91);
   - tabla de acción por rol y autorizar por Telegram (l. 96-131);
   - anticipos de pedidos (l. 16).
3. **`docs/inventario.md`:**
   - QR (l. 21);
   - mínimos de eleventa (l. 59-64);
   - conteo completo al arrancar (l. 97);
   - kits (l. 106).
4. **`docs/impresion.md`:** «Control Print sigue en uso» (l. 467-469) contra «ya se desinstaló» (l. 596), en el mismo
   documento.
5. **`docs/pruebas-en-tienda.md`:**
   - lo marcado como servicio entra al producto genérico de impresiones (l. 2146-2154). La prueba daría por falla lo que
     ahora es correcto;
   - las secciones de Control Print en la caja 2 y en la principal.
6. **`docs/guia-sucursal-2.md`:**
   - el turno compartido (A0-03);
   - las l. 100, 244 y 282 piden revisar «el cajón», y la l. 28 dice que no hay.
7. **`docs/propuestas/central-catalogo-unico.md`** (l. 64-66 y 276): dice que volver a «eleventa manda» «no pierde nada».
   Contra lo programado (A11-53).
8. **`docs/servicios.md`** (l. 7-31): recetas con descuento automático y «tiempo» por servicio. Es diseño viejo; choca con
   «pocas reglas».
9. **`docs/paridad-eleventa.md`:** revisada en octubre. No recoge:
   - el turno propio;
   - recibir en el POS;
   - el catálogo desde el POS;
   - los departamentos.
   - La sección 8 de este informe la pone al día.
10. **`docs/fase-1-varias-cajas.md:138`:** dice que la principal sube el respaldo fuera de la tienda. No existe (A12-04).
11. **En pantalla:**
    - `EstadoCaja.razor:146` promete el «respaldo fuera de la tienda» (A12-04);
    - `ActualizacionPrueba.razor:28` dice «el repositorio es privado» (A12-09 e).
12. **`docs/auditorias/auditoria-2.md` del commit auditado:** es anterior a #315. Las dos versiones suponen repositorio
    privado y un cajón en la parte B (no hay: R-K1).

**App.**

13. **`README.md:8`:** dice «no usa la red; solo cámara y vibración; no se conecta al POS». Contra el manifiesto y la 0.5.9.
14. **`docs/plan.md` de la app:**
    - «todavía no hay app» (l. 6);
    - un enlace a una rama vieja (l. 223);
    - «propuesta, para aprobar» (l. 231);
    - l. 32, anterior al enlace a dos sucursales.

**Contradicciones de la ola 0 y cómo quedaron.**

| # | Tema | Quedó |
|---|---|---|
| C1 | Turno compartido en la guía contra turno propio | Regla R-D6; A0-03 |
| C2 | Volver a «eleventa manda» «no pierde nada» | Compuerta P2: ofrecer esperar; A11-53 |
| C3 | Devolver en eleventa lo de otro turno | Compuerta P3: se queda como está |
| C4 | Catálogo y recibir, juntos o aparte | Regla R-F3; A0-01 |
| C5 | Costos a la vista en la bitácora | Compuerta P4: ocultarlos; A0-02 |
| C6 | Topes al capturar contra «sin topes en el cobro» | Compuerta P5: los topes se quedan |
| C7 | Repositorio privado contra público | Compuerta P1: públicos y limpios; A6-01 |
| C8 | Corte ciego sin PIN | Reglas R-D1 y R-D2; documento viejo |
| C9 | Ticket con QR | Regla R-A8 (sin QR); documentos viejos |
| C10 | Permisos por rol y Telegram | Reglas R-C1, R-C2 y R-I1; documento viejo |
| C11 | Mínimos de eleventa | Regla R-E6; documento viejo |
| C12 | Servicios en el genérico de impresiones | Regla R-G1 (#310); documentos viejos |
| C13 | Ctrl+E debajo del costo | Regla R-A6; recomendación superada |
| C14 | Control Print en uso | Regla R-G4; documentos viejos |
| C15 | El cajón de la sucursal 2 | Regla R-K1: no hay cajón |
| C16 | Recetas y tiempo por servicio | Reglas R-E8 y R-G2; diseño viejo |
| C17 | «Día D» contra «poco a poco» | Regla R-F1; documentos viejos |
| C18 | README de la app | Documento viejo |

### Huecos en pruebas automatizadas

La suite es amplia. Los huecos que importan son partes enteras que nunca corren en el CI, no pruebas sueltas.

| # | Flujo | Hueco | Qué lo cerraría (tamaño) |
|---|---|---|---|
| H1 | Todo lo que el puente escribe en eleventa, y el respaldo y la restauración del piloto | Las 228 pruebas contra Firebird se saltan en el CI | Firebird 2.5 como servicio en el job de Linux (chico a mediano) |
| H2 | La caja de Windows: impresora por cola, errores globales, la ventana, `Ctrl+Alt+H`, el portapapeles | El proyecto de pruebas no la referencia. El job de Windows instala, pero no abre la ventana | Pruebas de las clases sin ventana (mediano) y la parte B |
| H3 | La memoria a lo largo del día | `simular-cajas` dice «FUERA de la meta» y sale con 0 | Que la memoria fuera de meta haga fallar la corrida, o una prueba de «N rondas, el montón no sube» (chico) |
| H4 | Un trabajo de fondo que truena | Ninguna prueba | Un trabajo que lanza y el proceso sale con código distinto de 0 (chico; A3-03) |
| H5 | Permisos negados, acción por acción | No hay una tabla «acción, ruta, 403 sin permiso» para las 47 acciones. Sin prueba negativa: entrada de efectivo, abrir paquete, pedir compra | Una prueba con tabla (mediano) |
| H6 | La bandeja sin conexión | Nadie prueba que respete los permisos (A9-01) | Va con su arreglo |
| H7 | Una impresión cobrada mientras otra caja la cambia | La carrera A8-01 | Va con su arreglo |
| H8 | Instalación | Ninguna prueba corta una migración a la mitad (A12-02), arranca una versión vieja sobre base nueva (A12-05) o interrumpe `actualizar.ps1` (A12-03). El filtro del actualizador no se prueba con corridas ajenas (A12-01) | Una prueba por cada una; la de `actualizar.ps1`, en el CI de Windows cuando #315 lo permita |
| H9 | Enlazar el central | Sin PIN y con la llave del celular (AD-01) | Va con su arreglo (hecho en el #324) |
| H10 | La app | Ver A5-12: el contrato contra el POS solo corre con un POS levantado | Correrlo en el CI con una instancia de prueba (mediano) |
| H11 | Periféricos reales | La impresora térmica, el lector y el USB que se desconecta | Solo la parte B (no es hueco de código) |

**Cubierto, para no repetirlo:**

- cobro en línea y repetido con el mismo Id;
- devoluciones, también con promoción;
- entradas y salidas, y su cancelación;
- corte Z y corte del día;
- crédito y abonos;
- transferencias;
- kardex con candado;
- recibir (a ciegas y con factura);
- traspasos;
- contingencia, con el día simulado y la red caída en el CI;
- restaurar respaldos;
- quitar una PC.

---

## 3. Guion para la parte B (sucursal 2, un sábado o domingo)

Es para un agente en la PC de la sucursal 2, con el dueño presente.

- **Lo obligatorio:** los bloques 0 a 7 y el cierre. Unas **4 h 10 min**.
- **Si queda tiempo:** los bloques 8 a 11, unas 1 h 50 min más; pueden ir el otro día del fin de semana.
- Si se acaba el tiempo, se corta por abajo.

Junta, sin repetir, todo lo pendiente o de parte B de los borradores y las recetas de lo no concluyente:

| Hallazgo no concluyente | Paso del guion |
|---|---|
| A8-03 | 2.1 a 2.3 |
| A1-01 | 5.3 |
| A1-08 | 5.2 |
| A3-50 | 4.4 |
| A6-12 | 1.4 |
| A12-04 | 1.1 y 3.2 |
| A4-05 | 6.5 |
| A9-56 | 10.1 |
| A12-02, A12-03 y A12-05 | CI de Windows, fuera de la tienda (al final) |

### Reglas que no se rompen

- **Es producción.**
  - Nada se escribe en la base real del POS ni en la de eleventa.
  - Nada se instala ni se actualiza sin que el dueño lo apruebe en el momento.
- **Solo se mira y se mide.** No se cambia código ni configuración, y no se abre ningún PR.
- **Todo lo que escribe va a una instancia de prueba aparte:** con `preparar-prueba`, su carpeta, su puerto y el puente
  **apagado**.
- **Sin datos reales en las notas.**
  - Nada de códigos, nombres de productos o de clientes, importes, folios ni conteos del negocio.
  - Tiempos y memoria, sí.
  - Ningún PIN, llave ni clave de Firebird en archivos, comandos o registros.
  - De los registros se anotan solo las cifras de tiempo y un «sí o no». No se copian enteros.
- **Para lo que necesite al dueño** («pon papel de prueba», «conecta el celular»), se le pide y se espera.
- **La copia del repositorio en esa PC está atrasada:** no se compila ni se instala desde ella. Las herramientas salen del
  paquete de la última corrida verde del instalador.

**Qué se necesita.**

- El paquete de herramientas (`preparar-prueba`, `simular-cajas`, `observar-eleventa`).
- Una USB.
- Papel de prueba.
- Un PDF y una imagen de prueba, sin datos de clientes.
- El Bloc de notas.
- El celular con la app 0.5.9.

**Dónde quedan los resultados.**

- En `C:\auditoria-2\`, una nota por bloque.
- Cada nota con su hora y su evidencia (`comprobado-ejecución` si se vio, `inferencia` si no).

### 0. Antes de empezar (15 min, obligatorio)

1. **La versión.** Anotar la versión instalada (Configuración › Acerca de).
2. **El puente.** En `C:\ProgramData\PapeleriaPos\servicio.json`, sección `"Eleventa"`, revisar que `Escribir` esté en
   `false`. Si está en `true`, **detenerse** y avisar al dueño.
3. **La instancia de prueba.** Armarla con `preparar-prueba`: carpeta y puerto propios, distintos del 5080. Comprobar que
   contesta y que el puente está apagado en ella.
4. **Las impresiones.** Preguntar al dueño si van a la impresora real con papel de prueba o a una cola ficticia. Anotarlo.
5. **El Administrador de tareas.** Abrirlo en «Detalles», con estas columnas:
   - Memoria (espacio de trabajo privado);
   - Identificadores;
   - Objetos GDI;
   - Subprocesos.
6. **La primera lectura de memoria:** el servicio real, la caja y la suma de los `msedgewebview2.exe`.

### 1. Solo mirar (25 min)

| # | Para | Qué | Min | Qué decide |
|---|---|---|---:|---|
| 1.1 | A12-04, A12-08, A12-09 | En `C:\ProgramData\PapeleriaPos\`: cuántos archivos hay en `respaldos` y la hora del más reciente; cuántas carpetas en `actualizaciones`; el espacio libre de C:; si existe `Caja\github-token.dat`. Sin abrir ningún archivo | 5 | Si los respaldos llenan el disco; si hay un token guardado |
| 1.2 | A3-03 | Como administrador, `sc.exe qfailure PapeleriaPos`, y Servicios › PapeleriaPos › Recuperación, solo mirando. Debe decir «reiniciar» en los tres fallos. Revisar si está marcado «Habilitar acciones para las detenciones con errores» | 3 | Si no está marcado, A3-03 queda confirmado |
| 1.3 | A6-13, A9-06, A9-10 | En la cuenta de Windows con que trabaja el cajero: `whoami /groups` (buscar `S-1-5-32-544`) e `icacls C:\ProgramData\PapeleriaPos\Caja` | 3 | Si la cuenta es administradora, esos tres pesan más |
| 1.4 | A6-12 | Preguntar al dueño quién tiene la clave del Wi-Fi, si hay red de invitados y si clientes o vecinos usan la misma red que las cajas y el celular. Sin anotar la clave | 5 | Si la comparten, A6-12 sube a alto |
| 1.5 | A6-19 | `Get-NetFirewallRule` de la regla de las cajas, con `Get-NetFirewallAddressFilter` | 2 | Que diga `LocalSubnet`, y qué tarjetas cuentan |
| 1.6 | A9-50 | Configuración › Telegram: ¿hay algún chat enlazado? | 1 | Si no hay, los avisos de «después del corte» y «no se pudo subir» no llegan a nadie |
| 1.7 | A9-54 | Configuración › Efectivo y corte: ¿hay límite de efectivo? Solo sí o no | 1 | Si lo hay, A9-54 ya pasa hoy |
| 1.8 | A8-06 | `Get-Printer \| Select Name, KeepPrintedJobs, DriverName, PortName`, comparado con las colas de `caja.json` | 3 | Toda cola que se mide debe conservar lo impreso |
| 1.9 | A12-08 | El dueño, en GitHub: qué permisos tiene el token de la caja, si lo hay | 2 | Si tiene escritura, cambiarlo por uno de solo lectura |

### 2. Impresoras (35 min): decide A8-03

Desde Word y con la cola a la vista. En PowerShell, cada 5 s:
`Get-PrintJob -PrinterName "<cola>" | Select Id, JobStatus, PagesPrinted, TotalPages, SubmittedTime`.

| # | Para | Qué | Min | Qué mirar |
|---|---|---|---:|---|
| 2.1 | A8-03 | Sin papel antes de empezar: sacar las hojas de la impresora de inyección y mandar 3 páginas de prueba. Poner las hojas y anotar si salen las 3, y cuánto pasó desde «Impreso» hasta la primera hoja | 10 | Si Windows lo da por impreso antes de que salga, A8-03 queda confirmado. Si la primera hoja tarda más de 40 s (con las tarjetas del contador) o de 90 s (sin ellas), la caja dirá «0 de M» |
| 2.2 | A8-03 | Sin papel a la mitad: dejar 4 hojas, mandar 10 páginas y rellenar 2 minutos después | 10 | Lo mismo |
| 2.3 | A8-03 | Con una caja apuntando a la instancia de prueba, repetir el 2.2 y mirar F2 | 10 | Si queda «contó 4 de 10» y aparece una tarjeta «Copias o celular» con lo demás |
| 2.4 | A3-02 | En la instancia de prueba, con la impresora de tickets apagada o sin papel: una venta con F12. Después, prenderla | 5 | Si la caja dice «impreso» o «no salió»; si el trabajo se queda en la cola y sale solo después |

### 3. Restaurar en la instancia de prueba (15 min): la barra «respaldo y restauración»

| # | Para | Qué | Min | Qué mirar |
|---|---|---|---:|---|
| 3.1 | A12-06, barra mínima | En la instancia de prueba, nunca en la real: «Respaldar ahora», dos tickets de prueba, y restaurar desde la pantalla el respaldo de antes | 10 | Qué dice la caja mientras espera y al volver; que los folios sigan sin repetirse; que se pierdan solo los dos tickets |
| 3.2 | A12-04 | Con el dueño: dónde puede quedar una segunda copia sin comprar nada (otra PC de la tienda, o una USB si ya hay una), y si esa USB puede quedarse conectada | 5 | El lugar para el arreglo de A12-04 |

### 4. Los registros del día, solo leer (20 min)

En `%LocalAppData%\PapeleriaPos\registros\` (la caja) y `C:\ProgramData\PapeleriaPos\registros\` (el servicio).

| # | Para | Qué buscar | Min | Meta o pregunta |
|---|---|---|---:|---|
| 4.1 | M2, M8 | En el registro de la caja de un día normal, por hora, lo que tardaron los escaneos: la mitad, el 95 %, el 99 % y el más lento | 5 | Menos de 100 ms |
| 4.2 | A11-50, A4-05, M9 | «Lectura de eleventa · N ms» (mediana y peor), «Cobro con eleventa · el cajero esperó» y «Envío a eleventa · … ms» | 5 | Si una lectura pasa de 1 s; si alguna pasa de ~10 s y coincide con cobros que se fueron a la bandeja |
| 4.3 | M6 | «Respaldo en … en N ms» del día y del corte Z. En Rendimiento › Disco, si es SSD o HDD | 3 | Con HDD, mirar los cobros justo después de un corte Z |
| 4.4 | A3-50, A3-53 | ¿Hubo cobros «sin conexión» y líneas «Contingencia · subió la venta»? ¿Alguna «Su ticket salió con el folio»? Solo sí o no | 5 | Qué tan seguido pasa con la red de verdad |
| 4.5 | A11-58 | La pantalla de la bandeja del puente: si hay pendientes o por revisar, y la fecha del más viejo | 2 | Si se acumula sin que nadie lo atienda |

### 5. Foco, teclado y pantalla en la caja (70 min)

En la instancia de prueba, abierta en la ventana de la caja, grabando con `Win+Alt+R`.

| # | Para | Qué | Min |
|---|---|---|---:|
| 5.1 | Áreas 1 y 2 | Una venta completa solo con teclado: escanear, F10, cantidad, F2, F12 y el cambio. Anotar cada vez que el cursor quede donde no se ve | 15 |
| 5.2 | A1-08 | Oprimir Alt solo y enseguida escanear. Alt+Tab desde WhatsApp y escanear. `Ctrl+Alt+H` abierto desde la caja y cerrado con Esc. ¿La primera tecla llega al cuadro? | 5 |
| 5.3 | A1-01 | Con el lector como teclado y el **Bloc de notas** al frente (nunca un chat): escanear. ¿Se escribe ahí, y con Enter? Si alguna caja usa el lector por COM: escanear con otra ventana al frente y mirar Acerca de › Lector | 3 |
| 5.4 | Área 1 | Ir y volver de Word y WhatsApp con la mano derecha en el mouse: copiar la imagen de prueba, imprimir y regresar con un clic o con un atajo de la izquierda | 10 |
| 5.5 | A1-06 | Inventario › Etiquetas › una hoja de prueba con el cuadro de impresión real. Al cerrarlo, ¿responden Esc y F1? | 3 |
| 5.6 | Área 10 | Cuadros de Windows: guardar un Excel, imprimir, elegir un archivo. ¿A dónde vuelve el foco? ¿Windows o el navegador se roban Ctrl+P, Ctrl+S, F5 o Alt con un número? | 10 |
| 5.7 | A2-03 | Imprimir desde Word y medir, sin abrir F2, cuánto tarda en cambiar «Impresiones por cobrar» | 5 |
| 5.8 | A2-01, área 10 | F2 con 4 o más impresiones a la resolución real: cuántas tarjetas completas se ven. ¿Se ven completos la barra de teclas y el teclado del PIN? | 4 |
| 5.9 | P7-01, P7-02 | Contar clics y teclas desde «Imprimir» hasta «COBRADO», con uno y con dos clientes seguidos. `Ctrl+Alt+H` con la mano izquierda, sin soltar el mouse | 8 |
| 5.10 | Lector | Dos escaneos seguidos rápidos; uno con un panel abierto | 5 |

### 6. Memoria y recursos (30 min, en los huecos de lo demás)

| # | Para | Qué | Min | Qué mirar |
|---|---|---|---:|---|
| 6.1 | A3-04 | Anotar las columnas de `PapeleriaPos.Caja.exe` y cuántos `msedgewebview2.exe` hay. Abrir y cerrar «Juntar imágenes» 20 veces y «Quitar fondo» 10. Volver a anotar | 10 | Si algo sube en cada vuelta y no baja al minuto |
| 6.2 | A3-04 | Abrir y cerrar 10 trámites, sin cobrarlos | 5 | Que no quede un `msedgewebview2.exe` por trámite |
| 6.3 | M8 | En la caja de prueba: un ticket con unos 150 productos distintos de la base ficticia | 10 | Si el escaneo 150 tarda lo mismo que el 1 |
| 6.4 | M10 | Caja abierta 2 minutos sin vender | 2 | El procesador del servicio, en 0 a 1 % |
| 6.5 | A4-01, A4-05 | Memoria del servicio real, de la caja y de `msedgewebview2` al abrir, a media tarde y antes de cerrar, sábado y domingo, sin reiniciar nada | 3 por vez | Si pasa de 300 MB; si al cierre pasa claro de ~420 MB, A4-05 sube a medio |

### 7. El celular (30 min)

Los cobros, solo contra la instancia de prueba.

| # | Para | Qué | Min |
|---|---|---|---:|
| 7.1 | A5-10 | Con `adb logcat -s Conexion` a un archivo y la app enlazada al servicio real, **solo consultas** (buscar, ver un precio o una existencia): caminar a la bodega, al mostrador y al fondo, y regresar. ¿Dónde se cae, cuánto tarda en volver y qué dice? | 15 |
| 7.2 | A5-09 | Bloquear un minuto con la app abierta. En el verificador de la pantalla de bloqueo: ¿de cuándo es la copia? | 5 |
| 7.3 | A5-O02 | Contra la instancia de prueba: escanear, salir de la app con el código todavía frente a la cámara y volver. ¿Se suma otra vez? | 5 |
| 7.4 | Área 5 | Con una mano: ¿se alcanzan «Cobrar», «Siguiente cliente» y «Terminar conteo»? | 5 |

### 8. Si queda tiempo: flujos en la caja de prueba (45 min)

| # | Para | Qué | Min |
|---|---|---|---:|
| 8.1 | A9-05 | «Quitar un producto» en «Con autorización»: Supr. ¿Se quita sin pedir nada? ¿Sale «No quedó en la bitácora»? | 3 |
| 8.2 | A9-54 | Un límite de efectivo bajo; cobrar hasta pasarlo. ¿La franja dice el monto esperado? | 5 |
| 8.3 | A2-05 | Ticket en espera al cerrar el turno: F5 con un ticket abierto, cerrar el turno y abrir otro. ¿Qué dice el corte y qué ve el siguiente cajero? | 10 |
| 8.4 | Área 13 a | «Solo efectivo» apagado en la instancia de prueba: un abono en efectivo con la impresora sin papel. Un solo comprobante; la reimpresión pide motivo | 5 |
| 8.5 | Área 13 a | «Verificar transferencias» solo con teclado: Tab a «Llegó» y a «Rechazar», y un Enter de más | 3 |
| 8.6 | A13-50 | Una compra a ciegas: en «Sí, cerrar la compra», dos Enter muy rápidos. ¿Uno o dos renglones en Movimientos? | 5 |
| 8.7 | A13-55 | Tres tickets (efectivo con centavos, tarjeta, fiado) y una devolución. Leer «Venta de hoy», el corte del día y Reportes › Hoy. ¿Se entiende cuál es el efectivo? | 14 |

### 9. Si queda tiempo: documentos reales en la base de prueba (20 min)

Los documentos no salen de la PC, y no se reciben en la base real.

| # | Para | Qué | Min |
|---|---|---|---:|
| 9.1 | A13-52 | Una factura XML de un proveedor de la tienda en «Recibir con factura», sin recibirla. ¿Cuántos renglones reconoce? ¿Alguno de cajas queda como pieza? | 10 |
| 9.2 | A13-53 | Una nota PDF real en una compra a ciegas, comparada con el papel. ¿Falta algún renglón? ¿El total es el de la nota? ¿Avisó que repartió? | 10 |

### 10. Si queda tiempo: eleventa, solo mirar (25 min)

| # | Para | Qué | Min |
|---|---|---|---:|
| 10.1 | A9-56, A11-02 | ¿Se cobra todavía en eleventa en la sucursal 2? Abrir en eleventa las ventas del día y compararlas con el corte del POS, sin anotar cifras | 5 |
| 10.2 | A11-54 | Configuración › Licencia: la versión, y si se actualiza solo o lo ofrece al abrir | 2 |
| 10.3 | A11-57 | La hora de la PC que escribe contra la de la PC del servidor de Firebird; si Windows la pone sola | 2 |
| 10.4 | A11-58 | «Administrar cajas»: la caja del puente sigue activa y nadie entra en ella | 3 |
| 10.5 | A11-01 | Con el dueño y **el eleventa de ensayo** (nunca la base real): qué hace eleventa con un producto en negativo al vender, en F4 y en los reportes | 13 |

### 11. Si queda tiempo: con el dueño (20 min)

| # | Para | Qué | Min |
|---|---|---|---:|
| 11.1 | M1–M6 | Cuántos productos se venden por metro, y cuáles vienen en rollo de largo fijo y con código. Sin anotar nombres en el repositorio | 10 |
| 11.2 | Camino de la tarjeta | ¿Hay terminal de tarjeta? | 2 |
| 11.3 | P7-03 | Mandarse a un chat propio 2 PDF y 2 imágenes de prueba: ¿en qué carpeta quedan y con qué nombre? ¿Se pueden bajar varios a la vez? | 6 |
| 11.4 | P7-03 | Imprimir un PDF de prueba con el programa de siempre: ¿qué nombre enseña F2? | 2 |

Para P7-05, el dueño cuenta con palitos, un día normal, las preguntas de precio que llegan por WhatsApp, sin anotar quién
pregunta.

### Cierre (10 min, obligatorio)

1. Detener la instancia de prueba y apartar su carpeta. No se borra hasta que el dueño diga.
2. El servicio real, arriba. `Escribir` como estaba y el puente en su estado normal.
3. Una consulta en la caja real (buscar un producto) para ver que quedó lista.
4. Quitar lo de prueba de Descargas y de la cola de la impresora.
5. Releer las notas: sin datos reales. Copiar `C:\auditoria-2\` a la USB y decirle al dueño qué se llevó.

### Fuera de la tienda: el CI de Windows

En una rama desechable, cuando #315 esté en `main`:

1. **A12-03 y A12-02:** reproducirlos con un corte a media actualización y a media migración. Los pasos están en la
   carpeta de trabajo de la auditoría, fuera del repositorio, hasta que se arreglen.
2. **A12-05:** `actualizar.ps1 -Forzar` con un paquete viejo sobre una base ya migrada.

---

## 4. Propuestas

Las dos listas son de cosas que eleventa no tiene. Por la regla de alcanzar primero a eleventa, van después de los arreglos
de la sección 1, salvo que el dueño adelante alguna. Ninguna pide comprar nada.

### 4.1 Área 7: funciones nuevas para el mostrador

| # | Qué | Problema que quita | Valor | Tamaño | Evidencia |
|---|---|---|---|---|---|
| P7-01 | Lo impreso **en esta PC** y sin cobrar, a la vista del ticket y del cobro, sin detener nada | Hoy el chip de arriba cuenta lo de todas las PC, y tarda (A2-03). En hora pico se cobra el ticket y se queda la impresión | Alto: cuida dinero en cada ticket de hora pico | Chico (mediano con el aviso al instante) | ejec (la lista por cobrar ya trae la PC) y cód |
| P7-02 | `Ctrl+Alt+H` y luego **Espacio**: de vuelta a la caja con lo recién impreso aquí ya elegido en F2. Una tira «se registró» encima de WhatsApp | Quien imprime desde WhatsApp o Word con la derecha en el mouse tiene que cambiar de ventana, abrir F2 y buscar su tarjeta | Alto: cada trabajo impreso | Chico a mediano | cód |
| P7-03 | Lo que llegó por WhatsApp: qué falta imprimir, imprimir los PDF que faltan de una vez y cotizarlos sin buscarlos | Varios PDF de un cliente se abren e imprimen uno por uno | Alto en hora pico, **si** se confirma la premisa (parte B, 11.3) | Mediano (la lista) más grande (imprimir varios) | cód; premisa por comprobar |
| P7-04 | `Ctrl+Z` en la venta: deshacer lo quitado o el ticket eliminado, en vez de preguntar «¿seguro?» | Quitar un renglón o eliminar el ticket no tiene vuelta atrás | Medio a alto: raro pero caro | Chico a mediano | cód |
| P7-05 | Contestar precios por WhatsApp sin salir de WhatsApp (un producto, o la cotización de un PDF), sin tocar el ticket | Hoy se contesta pasando por la caja | Medio, según cuántas preguntas lleguen (parte B) | Mediano | cód |
| P7-06 | Juntar dos tickets del mismo cliente desde la espera | Dos tickets abiertos del mismo cliente | Medio a bajo | Chico | cód |
| P7-07 | La barra de teclas de la venta sigue al cursor (amplía A1-02 a toda la venta) | La barra es fija y enseña teclas que en ese momento hacen otra cosa | Medio a bajo: el cajero nuevo y las teclas equivocadas | Chico | cód |

**Orden recomendado.**

1. P7-01 y P7-02, juntas y primero: son chicas, cuidan dinero y tocan cada trabajo impreso.
2. Después P7-04 y P7-07, también chicas.
3. P7-03, solo si la receta 11.3 de la parte B sale bien.

**Descartadas o ya cubiertas** (para no volver a proponerlas):

| Idea | Por qué no va |
|---|---|
| Cambiar precio y mayoreo al recibir | Es R4 y va cuando el dueño la pida |
| Que el granel pregunte la cantidad al entrar | Ya se decidió que no |
| Descuento al total | No se usa |
| Listas escolares y encargos | Son la fase 4 |
| El celular arma el ticket y la caja lo cobra | Ya existe |
| Productos por metro | Son M1–M6, abajo |
| Juntar imágenes sin Word | El dueño eligió Word |
| Pantalla para el cliente, báscula y cajón | Equipo que no hay |

**Preguntas que dejan:** en el apéndice B.

### 4.2 Área 9 (b): productos que se venden por metro

**El problema.**

- Listón, forros, papel en rollo y parecidos se venden en fracciones de metro de un rollo abierto. Medir lo que queda en cada
  rollo, en cada conteo, no es viable.
- El POS ya vende por metro, lleva la existencia en metros y acepta presentaciones con factor («Rollo = 50 m»).
- Pero el conteo del día no distingue estos productos: pide «el total en metros». El cajero adivina el rollo abierto, y esa
  adivinanza entra al kardex como diferencia (`RegistroConteoCiclico.cs:52-62, 96-146`; `ConteoDelDia.razor:20`). Con meses,
  la existencia deriva y el faltante real se esconde.
- El camino de merma típico, medir 3 m y cobrar 1, no deja rastro.

**La idea.**

- El final de un rollo es un conteo exacto que llega solo: el rollo abierto tiene 0 m y lo que queda son rollos cerrados,
  que se cuentan rápido.
- Entre dos finales de rollo, lo vendido debería ser el largo del rollo, menos un poco de desperdicio.
- Eso corrige la existencia y dice qué tan bien se cobró cada rollo, sin medir nada.

| # | Qué | Tamaño | Por qué |
|---|---|---|---|
| M1 | Una presentación «Rollo de N m» en cada producto por metro con rollo de largo fijo, con su código si lo trae. Recibir y agregar en rollos | Sin código (catálogo, F3) | Es dato del producto, no una regla (R-E8). Deja contar rollos cerrados |
| M2 | Conteo del día **por rango**: lo de metro sin rollo no se elige. Lo de metro con rollo se cuenta en rollos cerrados más el abierto en tres opciones (casi lleno, a la mitad, casi vacío). Dentro del rango, no se mueve el kardex; fuera, se ajusta al punto medio | Chico | Deja de meter adivinanzas al kardex |
| M3 | **«Se acabó el rollo»:** en la venta, con el producto elegido, una tecla que pregunta solo «¿cuántos rollos cerrados quedan, contando el que vas a abrir?». La diferencia entra al kardex como conteo, con su renglón en la bitácora | Mediano | Un conteo exacto, gratis y en el momento natural |
| M4 | **Rendimiento por rollo:** con M3, lo vendido entre dos «se acabó», dividido entre el largo. En el corte del día: «rollos terminados hoy» y su porcentaje, marcado si queda abajo de un porcentaje de la tienda | Chico, después de M3 | Mide «medir 3 y cobrar 1», lo vendido por fuera y el desperdicio |
| M5 | **Recordatorio sin bloquear:** si desde el último «se acabó» ya se vendió más que un rollo, la caja pregunta «¿ya se abrió otro rollo?», sin detener la venta (R-A3) | Chico | Que nadie olvide avisar |
| M6 | **Tramos precortados** de los largos que más se piden (1 m, 2 m), con su propio código como presentación | Sin código (procedimiento y F3) | Quita la medición del mostrador en hora pico |

**Orden recomendado.**

1. M1 y M2 primero: son chicos y quitan el ruido de hoy.
2. Luego M3, con M4 y M5.
3. Con eleventa llevando el inventario (R-E2), M2 y M3 siguen el camino de «mandar conteos a eleventa».

**Antes, del dueño:**

- cuántos productos se venden por metro y cuáles vienen en rollo de largo fijo (parte B, 11.1);
- si prefiere M3 (avisar al acabarse el rollo) o solo M2 (rangos en el conteo).

---

## 5. Decisiones que le tocan al dueño

Quince, por tema, cada una con su recomendación. Las demás preguntas van en el apéndice B.

**Seguridad**

1. **Las llaves de caja (A6-10, AD-01).** ¿Se retoma ya la protección, o se espera al central?
   - **Recomendación:** lo mínimo ya (mediano):
     - PIN para usuarios y permisos, quitar un equipo y enlazar el central;
     - la llave del celular, sin administración;
     - el arreglo chico de AD-01.
   - La sesión completa, antes de encender el central.
2. **HTTP en la red de la tienda (A6-12, R-H6).** ¿Se acepta hasta el central?
   - **Recomendación:** sí, solo si el Wi-Fi de las cajas y el celular no lo usan clientes ni vecinos (parte B, 1.4).
   - Ya: la copia del celular sin hashes ni clientes (A6-11, chico).
   - TLS, antes del central.
3. **Lo que sube «sin conexión» de una caja que sí estaba en línea (A9-01, A9-02).** ¿Se rechaza, o entra «por revisar»?
   - **Recomendación:** entra «por revisar» y se ve en el corte del día, porque ya se cobró.

**Dinero y devoluciones**

4. **Devolver ventas pagadas por transferencia (A9-51, A9-51b, A13-01).**
   - **Recomendación:**
     - rechazada: nunca en efectivo;
     - por verificar: con la autorización de quien verifica transferencias;
     - si llegó: por el mismo medio. Esto cambia el «en efectivo» del 2026-10-03.
   - Además: el tope del cajero cuenta lo ya devuelto del mismo ticket, y las transferencias sin verificar avisan a los
     2 días y nunca desaparecen de la lista.
5. **«S» debajo del costo (A8-02; punto 8 del 2026-11-29).**
   - **Recomendación:** el mismo piso «nunca debajo del costo» que Ctrl+E, con su renglón en la bitácora, sin pedir ningún
     permiso nuevo.
6. **«Para revisar hoy» (A9-50).** ¿Un bloque en el corte del día, por cajero, con eliminados, descuentos, devoluciones,
   mermas, conteos, impresiones no vendidas y lo que llegó después del corte? ¿Y esos avisos en el «!» de la caja en vez de
   Telegram?
   - **Recomendación:** sí a los dos. Es lo que más cierra la merma, sin autorizaciones nuevas.
7. **La principal sin conexión (A3-53).** ¿Lleva una letra solo para lo que cobra sin conexión?
   - **Recomendación:** sí.

**Respaldos e instalación**

8. **La segunda copia del respaldo (A12-04, A12-06).** ¿Dónde, sin comprar nada? ¿Un respaldo cada hora en horario?
   - **Recomendación:** la otra PC o una USB si ya hay una, copiada cada día. Respaldo cada hora (unas décimas de segundo, sin
     detener la venta).
9. **La base dañada tras un apagón.** ¿Se sigue vendiendo, como hoy (y eso se pierde al restaurar), o la caja pide restaurar
   antes de seguir?
   - **Recomendación:** seguir vendiendo, con un respaldo «de rescate» cada hora y una herramienta para rescatar lo de
     después.
10. **Las actualizaciones (A12-08).**
    - **Recomendación:** el token de GitHub de la caja, de solo lectura; «Actualización», solo para quien tiene
      «Configuración de la tienda».

**eleventa**

11. **La sucursal 2 en eleventa.** ¿Se cobra ahí todavía? ¿Se agrega inventario, se ajusta, se dan de alta productos?
    - **Recomendación:** traer en la próxima visita una copia nueva de su base, sacada con su `gbak`, para medir su uso como
      el de la matriz. Fuera del repositorio.
12. **Qué agregar al puente (sección 8).**
    - **Recomendación:** los puntos 1 y 2 ya: son chicos y solo avisan.
    - El 3 (traer las ventas de eleventa), solo si se va a seguir cobrando en eleventa por meses.

**Caja y propuestas**

13. **Devolución parcial de una promoción (A13-02).**
    - **Recomendación:** recalcular en las promociones (3×2, segundo a mitad); el mayoreo, como eleventa mientras convivan.
14. **Cuándo las propuestas (sección 4).**
    - **Recomendación:** después de los arreglos de la sección 1.
    - Primero P7-01 con P7-02, y M1 con M2.
15. **La meta de memoria del servicio (A4-01).**
    - **Recomendación:** fijarla con lo que mida la parte B.
    - Si la PC principal tiene memoria de sobra, subir la meta en vez de reescribir el catálogo en memoria.

---

## 6. Lo medido

**Máquina y método, para todo lo de esta sección.**

- **La máquina:** la PC de desarrollo, Linux, 32 hilos, 31 GiB. Servicio en Debug, `net10.0`.
- **Los datos:** bases ficticias de `preparar-prueba`, en instancias propias, con Telegram, el descubrimiento, la impresora y
  eleventa apagados, salvo que la medición los pidiera.
- **Los tiempos:** con el candado de las suites y la carga anotada. Mediana y peor; «19 de 20» es el percentil 95. El
  simulador corrió en núcleos aparte.
- **Lo que falta:** en la tienda (Windows, una PC más vieja, el disco real, el antivirus) los tiempos serán mayores. Por eso
  la parte B lee los registros reales (bloques 4 y 6).

### 6.1 Área 4: tiempos contra las metas

| Medición | Resultado | Meta | ¿Cumple? |
|---|---|---|---|
| M1 · Arranque hasta que contesta | 3.5–3.9 s (Debug y Release igual) | Avisar en menos de 30 s | Sí |
| M2 · Escanear, contra la copia | Mediana 0.05 ms; 99 %, 0.29 ms | Menos de 100 ms en pantalla | Sí, con mucho margen |
| M2 · Buscar por nombre | Mediana 0.30 ms; 19 de 20, 1.7 ms | Menos de 300 ms | Sí |
| M2 · Cobrar en línea | Mediana 13 ms; peor 90 ms | Menos de 500 ms | Sí |
| M2 · Cobrar sin conexión | 91 ms | Menos de 300 ms | Sí |
| M2 · La red vuelve y la bandeja sube | 2.8 s | Menos de 2 min | Sí |
| M2 · Abrir la caja (copia completa) | ~0.5 s | Menos de 5 s | Sí |
| M2 · Memoria del servicio en el día pico | 337 MB antes, pico 373 MB | Menos de 300 MB | **No** (A4-01) |
| M3 · Consultas por petición | Sin N+1 en el cobro; todas por índice | — | Bien |
| M5 · Lo más lento con un año de datos (reporte de ventas del año) | 113 ms; 365 ms en frío | — | Bien |
| M7 · Memoria al final del primer día, catálogo ×4 | ~420 MB; sin reiniciar, +50–70 MB por día | Menos de 300 MB y sin crecer de un día a otro | **No** (A4-01) |
| M8 · Ticket grande, 400 renglones, sin navegador | 1.3 ms por cambio; no se redibuja todo | — | Bien. Con WebView2: parte B, 6.3 |
| M9 · Cada lectura del puente | ~28 KB por producto, cada 5 min (A4-05) | — | Medir en el piloto (parte B, 4.2 y 6.5) |
| M10 · Lo que corre solo | Temporizadores quietos; la vigilancia de la impresora, cada 5 s | — | Mirar el procesador en la tienda (parte B, 6.4) |

### 6.2 Crecimiento simulado a 6–12 meses (área 4, M4 y M6)

**Cómo se armó.**

- Base ficticia con el catálogo ×4.
- 100 días pico seguidos, de 240 tickets cada uno: **24 mil tickets** repartidos en el último año.
- Es un volumen alto para una papelería: sirve de techo, no de promedio.

**Lo que se midió.**

- **La base:** crece **unos 3.4 KB por ticket**. Con ese techo, de ~31 MB a ~112 MB en un año.
  - Lo que más crece: el kardex (30 %), los renglones de venta (23 %), las ventas (18 %).
  - Luego el renglón de «apertura del cajón», que nada lee (12 %, A4-02).
- **El cobro no se degrada:** mediana de 12 ms al principio, a la mitad y al final del año.
- **El respaldo** crece lineal con la base: de 182 ms a 617 ms en esta PC. Se guardan 30 días de copias completas, sin tope de
  espacio (A12-09 a).
- **La bandeja del puente** crece unos **14 MB por año** y no se purga (A11-58).
- **El WAL** se queda en 5–7 MB con uso normal. Con carga continua sin pausas, llegó a ~329 MB (A3-05).

### 6.3 Área 3 (a): memoria en un día largo

**Cómo se midió.** Rondas de 3 cajas simuladas × 1,000 tickets sin pausa, con su corte Z. Después de cada ronda, una
recolección de memoria completa y la foto. Unos 50 mil tickets en total.

**Resultados.**

- **No hay fuga.** La parte administrada que queda tras limpiar se mantiene en **46–50 MB** de la primera ronda a la última.
  Temporizadores, hilos y descriptores tampoco se mueven.
- **El tamaño total sí está fuera de la meta:** el proceso ocupa **390–510 MB**. Es el tamaño base:
  - el montón y lo nativo (SQLite y el compilador);
  - el código compilado, contado dos veces por la protección de memoria de .NET;
  - un Excel grande suma ~150 MB y casi no los regresa.
- **Ajustar el runtime con variables de entorno no acerca la meta** (área 4, M7). La mejor ganó ~13 MB.

### 6.4 Área 3 (b): fallas a propósito

| Prueba | Resultado |
|---|---|
| 5 `kill -9` del servicio a media venta, con 3 cajas | Cuadra; lo que se cobró sin conexión subió una vez; la base, sana |
| Disco lleno 33 s, con 2 cajas | Cuadra; lo de la bandeja subió al liberar; la base, sana |
| La base trabada 3.6 s, 8 veces | **No cuadra:** 3 de 300 en la ola 2, 6 de 300 en la ola 3 (A3-50) |
| Ventas por la bandeja a la vez que el corte Z | 14 de 15 rondas con ventas fuera del corte (A3-51) |
| El mismo cobro, la misma venta por la bandeja, la misma entrada, 8 a la vez | Una venta, un movimiento. La entrada repetida da 500 a las demás (A3-54) |

### 6.5 Área 11 (b): el puente después de meses

**Lado del POS** (bandeja sintetizada a un año).

- La consulta de «tickets de la vuelta»:
  - con la bandeja vacía, 1.5 ms;
  - con un mes, 5.4 ms;
  - con un año y 60 por revisar, 206 ms;
  - con un año y 660 por revisar, **6.1 s** (6.5 s en la ola 3).
- Con la lista de «esperan» leída antes: **5 ms** (A11-50).

**Lado de Firebird.** Bases inventadas con la estructura de índices de eleventa: un mes, un año y tres años, con 200 tickets
al día.

- **La lectura completa:** 106 ms en un mes, 173 ms en un año y 334 ms en tres años.
- **Dos consultas crecen sin índice:**
  - las devoluciones de la vuelta, hasta 300 ms;
  - el cambio de folio en el kardex, hasta 99 ms.

**De punta a punta**, con el servicio real contra un eleventa inventado.

- **30 cobros con un año en eleventa:** el cajero esperó una mediana de 0.06 s; el peor, 0.57 s.
- **Con tres años:** mediana de 0.09 s.
- **eleventa sin contestar, 150 cobros:**
  - el primero esperó 0.29 s y los demás nada;
  - al volver, los 150 pendientes se vaciaron en unos 8 s.
- **Con la PC de eleventa apagada en la tienda** (sin respuesta, no un rechazo): el primer cobro de cada minuto espera hasta
  2 s. Parte B, 4.2.

### 6.6 Área 12: respaldos y recuperación

- **El respaldo diario:** 138 ms y pasa `integrity_check`.
- **«Respaldar ahora»:** ~1 s.
- **Restaurar:** ~1.1 s. Aguantó **26 de 26** apagones a media restauración.
- **Un apagón a media migración:** **3 de 14** cortes en la ola 2 y **2 de 17** en la ola 3 dejaron la base sin arrancar
  (A12-02).
- **Las pruebas filtradas de respaldo, restauración y apagones:** **157 de 157** pasan, con Firebird.

### 6.7 Delta contra `main`

Con el central apagado, `main` da el mismo esquema y el mismo cuadre que `2a39a386`, en:

- arrancar;
- venta;
- corte Z;
- corte del día;
- migración pendiente;
- `simular-cajas` con caída de red.

Al enlazar a un central falso (AD-01), la subida completa de la base ficticia se marcó en ~0.1 s: no se ve que detenga el
cobro.

---

## 7. La curva de aprendizaje (área 10)

**Cómo se hizo.**

- Un agente aislado hizo de cajero nuevo, en su primer día, sin leer los documentos.
- Usó la instancia de prueba, la caja del navegador a 1366×728 y la base ficticia.
- Lo de Windows (teclas robadas, pantallas de 800×600, cuadros nativos) quedó para la parte B, bloque 5.

### 7.1 Cada tarea del cajero

- **Primera hora:** sale sola la primera vez o al segundo intento.
- **Unos días:** hay que saber un truco que la pantalla no dice.
- **Siempre cuesta:** pasa pocas veces al mes, tiene muchos pasos o castiga un error sin avisar.

| Tarea | Primera hora | Unos días | Siempre cuesta | Por qué |
|---|:-:|:-:|:-:|---|
| Entrar (letra y PIN) | ✓ | | | El teclado del PIN se recorta a 800 px |
| Abrir turno | ✓ | | | «Fondo» hay que explicarlo; Enter vacío abre con $0 |
| Vender por código | ✓ | | | Ofrece «darlo de alta aquí» a un cajero |
| Vender por nombre | ✓ | | | Enter agrega la primera presentación, no la del precio «desde» |
| Consultar existencia | ✓ | | | «En tienda» sin unidad |
| Efectivo y cambio | ✓ | | | La pantalla de cambio es clara; no deja cobrar de menos |
| Ticket en espera y retomarlo | ✓ | | | F5 manda a espera el ticket actual sin preguntar |
| Entrada y salida de efectivo | ✓ | | | Enter no dice nada si falta el motivo |
| Por metro | | ✓ | | Nada dice «por metro»; hay que saber `1.5**` |
| A granel | | ✓ | ✓ | Entra 1 kg completo sin pedir el peso y **no avisa** |
| Artículo sin código | | ✓ | | Es Ctrl+P, no «Varios» (Ins) |
| Tarjeta | | ✓ | | Alt+T solo sirve después de F12; **no pregunta si la terminal aprobó** |
| Transferencia | | ✓ | | «Queda por verificar»: no dice quién ni cuándo |
| «Nota» | | ✓ | | Parece forma de pago y no lo es |
| Copias | | ✓ | | La cantidad va antes del rápido |
| Impresiones (F2) | | ✓ | | La tarjeta elegida casi no se ve (A2-02); el corte no avisa (A2-04) |
| Consultar un precio (F9) | | ✓ | | Solo acepta código, y un Enter de más vende |
| Corte | | ✓ | | Está en «Salir» (Ctrl+S); «Corte X/Z» no se entiende |
| Devolver | | ✓ | ✓ | Enter en «Motivo» devuelve sin preguntar; no enseña cómo se pagó |
| Pago mixto | | | ✓ | Alt+T borra el efectivo escrito; pasa pocas veces |
| Fiado | | | ✓ | Solo aparece con cliente; **no avisa del saldo vencido** |
| Cancelar | | | ✓ | Pide al encargado, aunque la lista de límites parece decir otra cosa |
| Impresión con servicio | | | ✓ | Muchos pasos y sin precio sugerido |

### 7.2 Conocimientos mínimos antes de sentarse en la caja

- **Teclado:**
  - qué son F1 a F12, Supr, Ins, Esc, Tab, Alt y Ctrl con otra tecla;
  - escribir `*`, `/`, `+`, `-` y el punto decimal sin mirar;
  - moverse con las flechas.
- **Windows:** lo básico, y que algunas teclas se las roba Windows o el navegador.
- **Dinero:**
  - contar y dar cambio;
  - qué es el fondo;
  - qué es una entrada o una salida de efectivo;
  - qué es el corte;
  - el redondeo al peso.
- **Tienda:**
  - cuándo un pago con tarjeta está aprobado;
  - cómo se comprueba una transferencia;
  - a quién se le fía;
  - el precio de cada servicio;
  - qué se vende por metro y qué por kilo.
- **Palabras del programa:** folio, ticket en espera, artículo común, rápidos, fiado, corte X y corte Z, «al peso», «por
  verificar», «autoriza», bitácora, conteo del día, merma.

### 7.3 Hoja junto a la caja (una página)

**Lo que hay que memorizar, porque la pantalla no lo dice o lo dice solo al principio:**

1. Los comandos del cuadro: `3*algo`, `5++`, `2--`, `40**`, `.25**`, `-folio` y `/`. La tabla de ejemplos desaparece en
   cuanto hay algo en el ticket.
2. Alt+T, Alt+R y Alt+C solo sirven después de F12.
3. «Nota» no es forma de pago.
4. «Crédito» solo aparece si antes se elige cliente (Ctrl+L).
5. El artículo sin código es Ctrl+P.
6. Lo de metro o kilo entra como 1 completo: hay que cambiar la cantidad.
7. El corte está en «Salir» (Ctrl+S).
8. F9 solo acepta código, y un Enter de más vende.
9. El precio de cada servicio, al marcar una impresión como servicio.
10. Las devoluciones salen en efectivo, aunque se haya pagado con tarjeta o transferencia. Hay que saber qué hacer en ese
    caso.
11. Cancelar pide al encargado.

**Los seis casos raros, con 2 o 3 pasos cada uno:**

- cancelar con autorización;
- devolver una venta pagada con tarjeta o transferencia;
- fiar a quien debe;
- marcar una impresión como servicio;
- pago mixto;
- cerrar el turno con un ticket en espera.

**Lo que más ayuda:** «/» enseña todas las acciones con su tecla y los límites del cajero.

### 7.4 Para el manual de procedimientos (no es código; del área 9 b)

1. Siempre se entrega el ticket, con un letrero «si no te dan ticket, pídelo». Nada se cobra «y luego lo paso».
2. Cada quien entra con su PIN (Ctrl+U) antes de cobrar (A9-D50).
3. Un ticket cobrado no se deja en espera. Al cerrar el turno, cada ticket en espera se explica.
4. La devolución lleva:
   - el ticket original;
   - la firma y un teléfono del cliente en el comprobante.
   - El encargado las revisa al día siguiente.
5. Las salidas, con la nota o el recibo grapados al comprobante firmado.
6. El conteo del día lo hace alguien distinto de quien atendió ese turno (A9-53).
7. Sin cajón: el efectivo en un solo lugar, y el fondo se cuenta al abrir frente al encargado.
8. Lo que sale mal de la impresora va a una charola para que el encargado lo vea antes de tirarlo.
9. Mientras el rastreo de copias no esté prendido, se anota el contador de la copiadora al abrir y al cerrar.
10. Las transferencias se verifican el mismo día.
11. Lo dañado se aparta para que lo vea el dueño.
12. Cada noche, 5 minutos al corte del día, sobre todo a «Para revisar hoy» (A9-50).
13. Por metro: una cinta fija al mostrador; al acabarse un rollo, avisarlo en la caja (M3).

### 7.5 Lo que la pantalla podría decir mejor

**Palabras que engañan**, con el nombre propuesto:

| Hoy dice | Propuesta |
|---|---|
| «Nota» | «Comentario en el ticket» |
| «Varios» | «Cantidad y código» |
| «Salir» | «Cerrar turno / corte» |
| «Al peso» | «Efectivo redondeado» |

**Teclas repetidas.** F1 y F4 cambian de significado según la pantalla: una sola tecla para cobrar, igual en todos lados.

**Una pregunta, solo donde un error cuesta:**

- el granel que entra como 1 kg;
- el Enter en «verificar»;
- «Eliminar este ticket»;
- la tarjeta antes de que apruebe la terminal;
- fiar con saldo vencido.

---

## 8. El puente con eleventa (área 11)

### 8.1 Fuentes y fecha

- **La ayuda oficial de eleventa**, en su sitio, sección «aprender», consultada el **2026-12-03**. La última versión de
  eleventa 5 que lista es la **5.50.04** (13/05/2025); también hay una 6.
- **La versión de la tienda:** **5.10.3.21**, edición MultiCaja, según las copias. Falta confirmarla en las dos tiendas
  (parte B, 10.2).
- **El uso en la tienda** sale de la copia de la base de la matriz del **2026-10-24**, leída solo con consultas (ejec).
  - «Sin huella»: la función no escribe nada en la base (un reporte, una pantalla), así que la copia no dice si se usa.
  - **La copia de la sucursal 2 solo tiene el ensayo**: su uso real no se sabe todavía (decisión 11).
- **Lo dicho por el dueño en los documentos**, y la compuerta del 2026-12-03:
  - sí se usan los reportes de inventario de eleventa;
  - no se usan importar y exportar Excel, el actualizador masivo ni el descuento al total.
- **Quién lo hace hoy:** según los documentos, en las dos tiendas todo se hace en eleventa. El POS de la sucursal 2 está en
  piloto, leyendo (E1) y sin escribir. La parte B (10.1) lo confirma.
- **Lo que hace el puente.**
  - **Lee cada 5 minutos**, en una foto de solo lectura:
    - departamentos y productos;
    - existencias, promociones, usuarios y el último folio;
    - con el piloto, los turnos de su caja y las devoluciones de los tickets del POS de los últimos 31 días.
  - **No lee** las ventas, entradas, salidas ni cortes de eleventa.
  - **Escribe**, con «Escribir» prendido:
    - ventas, cancelaciones y devoluciones;
    - entradas, salidas y el cierre del turno;
    - los ajustes de un conteo, si se prende;
    - las recepciones, con «Recibir mercancía en el POS»;
    - en E2, productos y departamentos.

### 8.2 Las funciones de eleventa 5 y qué pasa mientras conviven

**Las columnas.**

- **Uso:** a diario, alguna vez, nunca, o se desconoce.
- **E1 y E2:** qué pasa si la función se hace **en eleventa** mientras conviven.
- **En el POS:** qué pasa si se hace en el POS.
- En **E3** (ya sin eleventa), el POS hace todo y el puente nada.

| # | Función | Uso en la tienda | ¿El POS la hace? | Hecha en eleventa (E1) | Hecha en eleventa (E2) | Hecha en el POS mientras conviven |
|---|---|---|---|---|---|---|
| C1 | Vender | A diario | Sí | Al POS llega solo la existencia, como diferencia de conteo, y el folio | Igual | Va a eleventa con «Escribir» |
| C2 | Artículo común | Alguna vez | Sí (Ctrl+P) | No llega al POS | Igual | Va como común |
| C3 | Granel | A diario | Sí, con fracciones | Pasar de pieza a granel llega con aviso. Al revés («Cambiar a kit», que la tienda usa) no llega: quedan distintos | El cambio de unidad no viaja | Va con la cantidad tal cual |
| C4 | Mayoreo F11 | A diario | Escalas por cantidad | Llega el precio de mayoreo | **No se compara ni se avisa** (A11-03) | Va con lo ahorrado |
| C5 | Descuento por renglón | Alguna vez | Sí, con permiso y límite | Al POS solo llega la existencia | Igual | Va como descuento de eleventa |
| C6 | Tickets pendientes | Alguna vez | Sí (F6 y F5) | Cada programa tiene los suyos | Igual | Igual |
| C7 | Otras formas de pago | Nunca | Sí | — | — | Bloqueadas mientras escribe (solo efectivo) |
| C8 | Devolver y cancelar | Alguna vez, siempre del mismo turno | Sí | Vuelve al POS si es de un ticket del POS de los últimos 31 días (A11-04) | Igual | Va solo lo del turno abierto del puente |
| C9 | Entradas y salidas a mano | Ninguna en el último año | Sí (F7 y F8) | No llega al POS | Igual | Va al turno de eleventa |
| C10 | Turno y corte | A diario | Sí, a ciegas | Con turno propio, el puente usa una caja de eleventa que nadie usa | Igual | El corte del POS es solo lo suyo |
| C11 | Folio único | A diario | Una serie por caja | El siguiente va después del último de eleventa | — | Toma el siguiente al escribir |
| C12 | Dar de alta un producto | Varios días por semana | Sí | Llega en 5 minutos o menos | Se toma en el POS, con aviso | E1: solo en el POS, va como común. E2: va a eleventa |
| C13 | Cambiar nombre o precio | Alguna vez | Sí | Llega | Se le vuelve a poner lo del POS, con un aviso que no se guarda | E2: va a eleventa |
| C14 | Cambiar el costo (también desde F4) | Alguna vez | Sí | Llega | **No se compara ni se avisa** (A11-03) | E2: va solo el capturado a mano |
| C15 | Departamentos | Alguna vez | Sí | No llegan (decidido: los manda el POS desde el 2026-11-07) | Vuelve lo del POS | E2: van a eleventa |
| C16 | Eliminar un producto | Alguna vez | Sí | Queda inactivo en el POS | Se vuelve a dar de alta allá con otro Id | E2: baja si la existencia allá es 0 |
| C17 | Promociones por cantidad | Nunca | Sí | Llegarían | No se toman | No van |
| C18 | Kits | Nunca | El tipo existe | — | — | — |
| C19 | Importar Excel, actualizador masivo | No se usan (compuerta) | Sí | Como C12 a C16 | Lo del catálogo se revierte con aviso | — |
| C20 | Agregar inventario (F4) | A diario, desde las dos cajas | Sí (agregar, a ciegas, con factura) | La existencia llega como diferencia de conteo, no como surtido | Igual | Con «Recibir mercancía en el POS», va como su F4 |
| C21 | Ajustes | Alguna vez | Sí (cerrados mientras lee) | La existencia llega sin motivo ni autor | Igual | Solo el conteo del celular, si se prende |
| C22 | Existencia negativa | Nunca: la opción está apagada | Sí: la existencia nunca detiene la venta | — | — | **Puede dejar negativa la existencia de eleventa** (A11-01) |
| C23 | Mínimos y «productos bajos» | Los mínimos están puestos | Sí: los manda el POS desde el 2026-11-07 | No llegan (decidido) | No llegan | El reporte de eleventa se queda con los mínimos viejos |
| C24 | Reportes de inventario, movimientos y kardex | Sí se usan (compuerta) | Sí | El de eleventa trae todo, también lo del POS | Igual | — |
| C25 | Reporte de ventas, corte del día, historial | El de ventas lo usa el dueño | Sí | El de eleventa es el de toda la tienda; el del POS, solo lo suyo. **Para ver la tienda completa hay que abrir eleventa** | Igual | — |
| C26 | Cajeros | Pocos, sin altas recientes | Sí, con PIN | Llegan el alta, el nombre y la baja; nunca la clave ni los permisos | Igual | No van a eleventa |
| C27 | Compras, crédito, clientes, facturación | Nunca | Sí | — | — | Bloqueados mientras escribe |
| C28 | Respaldo y restaurar | El respaldo al salir está prendido en la sucursal 2 | Sí, los del POS | El puente detecta una restauración de eleventa y deja de escribir; hace su propio `gbak` | Igual | — |
| C29 | Notas, corte por correo, límite de efectivo, nube, recargas, terminales | Nunca | Notas y límite, sí | — | — | Las notas se quedan en el POS |

**En resumen.**

- **La tienda usa de eleventa a diario:**
  - vender en efectivo;
  - granel;
  - mayoreo F11;
  - agregar inventario (F4);
  - turnos y cortes.
- **Lo que todavía obliga a abrir eleventa:**
  - C25, el reporte de ventas y el corte del día de toda la tienda;
  - en E1, también las altas, los precios y F4 (C12 a C16 y C20).

### 8.3 Lo que conviene agregar al puente si la convivencia se alarga

En orden: primero lo que evita dinero o existencias que no cuadran, luego el trabajo doble y lo que obliga a abrir eleventa.
Todo es algo que eleventa ya hace.

| # | Qué | Sentido | Evita | Tamaño | Riesgo |
|---|---|---|---|---|---|
| 1 | Aviso persistente de lo cambiado en eleventa con el POS mandando, incluidos F11 y el costo (A11-03) | eleventa → POS, solo aviso | Dos cajas cobrando distinto el mayoreo; un F4 en eleventa por costumbre sin que nadie lo sepa | Chico | Bajo: no escribe en eleventa |
| 2 | Lo que quedó negativo en eleventa por ventas del POS (A11-01) | eleventa → POS, aviso | Un cajero de eleventa trabado; existencias que no cuadran | Chico | Bajo. Antes, observar con el eleventa de ensayo (parte B, 10.5) |
| 3 | Las ventas cobradas en eleventa, al historial del POS, poco a poco (A11-02, A9-56) | eleventa → POS, solo lectura | Un sugerido que pide de menos; abrir eleventa para el reporte de toda la tienda (C25) | Mediano: reutiliza la importación final | Bajo. Vale solo si se seguirá cobrando en eleventa (decisión 12) |
| 4 | La vuelta de devoluciones sin el tope de 31 días, o un aviso fuera de él (A11-04) | eleventa → POS | Ventas del POS con devoluciones que no tienen | Chico | Bajo |
| 5 | Mínimo y máximo, del POS a eleventa | POS → eleventa | Que «productos bajos» diga una cosa en cada programa. Solo si alguien sigue usando el de eleventa | Chico | Bajo. Antes, observar qué más toca el cambio de un mínimo |

**Lo que no conviene agregar**, porque sale más barato dejar de hacerlo en eleventa:

| Qué | Por qué |
|---|---|
| Otras formas de pago, crédito, abonos, clientes y facturación | Nunca se usaron en eleventa, y el POS los bloquea mientras escribe |
| Las entradas y salidas de eleventa hacia el POS | No hubo ninguna en el último año |
| El motivo y el autor de los ajustes de eleventa | La existencia ya llega |
| Departamentos de eleventa hacia el POS | Los manda el POS, por decisión del dueño |
| Devolver en el POS lo de otro turno o de otra caja de eleventa | No pasó ni una vez en un año |
| Cambiar un código desde el POS | El código es la llave de ventas y devoluciones en eleventa; mientras convivan, no se cambian códigos |
| La unidad («Cambiar a kit»), los kits y las promociones por cantidad | No se usan; el cambio de unidad se hace de un solo lado |
| Notas del ticket | Nadie las pone en eleventa |
| Compras, órdenes y proveedores | Apagados en eleventa |
| F4, Excel y el actualizador masivo con el POS mandando | Lo decidido es no conciliarlos. Con el punto 1, al menos se sabe que pasó |
| Nube, recargas, pago de servicios y terminales | No se usan |

### 8.4 Para volver a «solo eleventa» sin perder nada (área 11 b)

El orden seguro:

1. Dejar que la bandeja se vacíe.
2. Apagar «el POS manda» (hoy descarta sin ofrecer esperar: A11-53).
3. Apagar «Escribir» (hoy lo pendiente se queda sin mandar y sin aviso: A11-52).
4. Hasta el final, apagar la lectura.

Mientras A11-52 y A11-53 no se arreglen, se revisa la bandeja a mano antes de cada paso.

---

## Apéndice A · La verificación de la ola 3

**Descartados en la verificación: ninguno.** Ningún hallazgo verificado resultó falso. Algunos cambiaron de gravedad, y uno
se separó en dos.

| ID | Veredicto | Gravedad: borrador → final | Ajuste principal |
|---|---|---|---|
| A5-01 | confirmado con ajuste | crítico → crítico | El arreglo, sin bloquear la venta (R-A1) |
| A5-02 | confirmado con ajuste | alto → alto | Sí hay un «deshacer» escondido, pero del ticket entero |
| A5-03 | confirmado | medio → medio | No hay dinero ni existencias equivocadas |
| A6-10 | confirmado con ajuste | alto → alto · decisión | Alcanza toda ruta con `usuarioId`; crece en `main` |
| A6-12 | confirmado con ajuste | alto → **medio** · decisión | Alto si el Wi-Fi lo comparten clientes |
| A9-01 | confirmado | alto → alto | Alcanza más de lo que decía la ficha |
| A9-02 | confirmado con ajuste | medio → medio | El cierre falso depende de su hora |
| A8-02 | confirmado con ajuste | alto → **medio** · decisión | El dueño decidió que «S» se queda (2026-11-29) |
| A8-03 | **no concluyente** | alto → alto si se confirma | Falta la impresora real (parte B, bloque 2) |
| A9-50 | confirmado con ajuste | alto → **medio** | Se puede buscar a mano; falta juntarlo y empujarlo |
| A9-51 | confirmado con ajuste | medio → medio | La devolución en efectivo de lo que sí llegó es una decisión |
| A9-51b | confirmado | — → **alto** | Separado de A9-51 |
| A12-01 | confirmado con ajuste | alto → **medio** | Mitigado con la aprobación para gente de fuera |
| A12-02 | confirmado con ajuste | alto → alto | El arreglo no debe depender del texto del error |
| A12-03 | confirmado con ajuste | alto → alto | Sale con 10 y «quedó instalada»; peor que la ficha |
| A12-04 | confirmado con ajuste | alto → alto | La caja además promete un respaldo fuera |
| A1-01 | confirmado con ajuste | alto → **medio** | Hoy ninguna PC usa el lector por puerto |
| A11-50 | confirmado | medio → medio | 6.5 s; el cobro no espera |
| A13-52 | confirmado | medio → medio | — |
| A3-50 | confirmado con ajuste | medio → medio | 6 de 300; la ventana de devolver atenúa |

**Sin verificar en la ola 3, con la gravedad del borrador:**

- A5-O02 y A5-O04 (del emulador). A5-O04 falta contrastarlo con las reglas del conteo.
- Los medios y bajos que no estaban en la lista de la verificación.

## Apéndice B · Otras preguntas para el dueño

**Caja**

- **F1 y F2 en el cobro:** ¿solo después de F12, y no tras un clic o un Tab (A1-02)? Recomendación: sí.
- **Esc en el cobro:** ¿quita también la tarjeta, la transferencia o el crédito agregados (A1-03)? Recomendación: sí.
- **Al cerrar el turno:** ¿avisar las impresiones por cobrar de toda la sucursal (A2-04)? Recomendación: sí, sin bloquear.
- **El lector por puerto con la caja detrás:** ¿meter lo leído al ticket con un aviso, o solo avisar que no entró (A1-01)?
  Recomendación: solo avisar.

**Celular**

- **Conteos de más de 500 productos:** ¿la app los parte sola, o se sube el tope (A5-04)?
- **Marcar el celular:** ¿lo cobrado se marca siempre con el celular de origen, para que el corte lo separe (A5-D1)?
  Recomendación: sí.
- **La copia del verificador:** ¿cuánta antigüedad se tolera antes de avisar (A5-09)?
- **Versiones:** ¿el POS rechaza con un aviso claro una app más vieja de lo que entiende, y la app avisa al revés (A5-05)?
  Recomendación: sí.

**Seguridad y privacidad**

- **Nombres de documentos:** ¿se neutralizan ya a los 7 días, como la miniatura (A6-15)? Recomendación: sí, es chico.
- **El paquete de soporte:** ¿sale de la tienda? Si sí, quitarle los datos de los clientes (A6-16).

**Control**

- **«Con autorización»:** ¿solo en los 11 permisos que tienen ventana, y los demás Puede o No (A9-05)? Recomendación: sí.
- **El encargado:** ¿debe poder cerrar el día si el dueño no está? Recomendación: no; el dueño lo cierra al día siguiente.
- **El aviso de retiro:** ¿basta «haz un retiro», sin el monto (A9-54)? Recomendación: sí.
- **El conteo del día:** ¿está bien que lo haga el mismo cajero (A9-53)? Recomendación: dejarlo a la vista y rotarlo.

**Impresiones**

- **Mientras eleventa cobre:** ¿una salida «se cobró en eleventa» en F2 que no cuente como pérdida? Recomendación: sí, chica.

**Compras**

- ¿Algún proveedor ha mandado una factura sustituida de mercancía que ya había llegado (A13-51)?
- ¿Facturan por caja con el código de la pieza (A13-52)?
- ¿Se usará «Compras y notas» con la nota en PDF (A13-50, A13-53)?
- ¿El flete entra al costo?

**eleventa**

- ¿eleventa se actualiza solo? ¿Se piensa actualizar mientras convive (A11-54)?
- ¿Quién atiende los «por revisar» de la bandeja, y cada cuánto (A11-50, A11-55)?
- ¿Se hacen conteos o ajustes en eleventa mientras conviven (A11-55)?
- ¿Sirve un renglón de «cuadre con eleventa» en el corte (A11-56)?
- ¿Se usa el sugerido de compra del POS mientras eleventa vende (A11-02)?
- ¿Cuánto se seguirá cobrando en eleventa?

**Propuestas del área 7**

- **P7-02:** ¿Espacio abre F2 con lo de esta PC ya elegido, o lo agrega directo? Recomendación: abrirlo elegido.
- **P7-01:** ¿«impresas aquí sin cobrar» cuenta desde el último cobro de esta caja? Recomendación: sí.
- **P7-04:** ¿Ctrl+Z regresa también un ticket eliminado? Recomendación: sí, por unos minutos.
- **P7-05:** ¿la línea que se copia lleva «hay o no hay», o solo el precio?
- **Las letras del panel:** ¿de la mano izquierda, o por su inicial? Recomendación: Espacio para «a la caja»; para lo demás,
  lo que alcance la izquierda.

## Apéndice C · Líneas que se movieron en `main` `5b525b6f`

Ninguno de estos hallazgos se arregló en `main`: solo cambió su línea.

| ID | En `2a39a386` | En `5b525b6f` |
|---|---|---|
| A12-02 | `BaseDeDatos.cs:40-46` | `:40-56` |
| A12-03 | `instalar-pc.ps1:1502`, `:1685-1704` | `:1504`, `:1687-1706` |
| A12-05 | `BaseDeDatos.cs:146` | `:156` |
| A12-07 | `Configuracion.razor:1938` | `:1956` |
| A12-08 | `Configuracion.razor:893-901`, `:930-936` | `:911-919`, `:948-954` |
| A3-03 | `Program.cs:375-384` | `:400-409` |
| A3-05 | `ClienteCaja.cs:1711-1765` | `:1727-1781` |
| A3-50 | `ClienteCaja.cs:646-669`, `:2111-2133` | `:662-685`, `:2127-2149` |
| A3-53 | `ClienteCaja.cs:2111-2118` | `:2127-2134` |
| A13-04 | `ClienteCaja.cs:1212` | `:1228` |
| A9-09 | `ClienteCaja.cs:680` | `:696` |
| A6-19 | `instalar-pc.ps1:1560` | `:1562` |
| P7 (propuestas) | `ClienteCaja.cs:1667`, `:561-562` | `:1683`, `:577-578` |

Sin cambios en `main`:

- `actualizar.ps1`;
- los archivos de la bandeja, de seguridad y de cobro del celular;
- `RegistroCaja.cs`, `ServicioControl.cs` y `Transporte.cs`;
- `appsettings.json`.
