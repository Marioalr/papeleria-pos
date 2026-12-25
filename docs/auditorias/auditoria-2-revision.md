# Auditoría 2 — Revisión final de cierre (olas 1 a 3, puente y central)

> **Corte auditado:** `origin/main` del POS en `4ef59b99` (hasta PR #437, PR #440 `aced184a` y PR #439 `4ef59b99`) y `origin/main` de la app Android en `ab7e3b4` (etiqueta `v0.5.13`, PR #52).
>
> **Reglas de este documento:** inventario neutral de los 130 hallazgos canónicos de [auditoria-2-informe.md](auditoria-2-informe.md), más el cierre técnico de puente, central y panel. Sin datos reales de la tienda y sin pasos de reproducción de incidentes de seguridad.

---

## 1. Resumen ejecutivo

| Medida | Cantidad | Puntos (de 250) | Notas |
|---|---|---|---|
| **Hallazgos totales del informe** | **130** | **250** | 1 crítico (10), 10 altos (5), 73 medios (2), 44 bajos (1), 2 sin puntaje |
| **Cubiertos completos en código y pruebas** | **112** | **220** | 1 crítico (10) + 8 altos (40) + 67 medios (134) + 36 bajos (36); incluye despliegue físico pendiente en `A6-12` / `A12-03` / `A12-04` |
| **Parciales con código pendiente / tienda** | **4** | — | `A11-01` (medio: aviso listo, falta observar en tienda) + 3 grupos bajos (`A1-09`, `A2-07`, `A6-19`) |
| **Pendientes en tienda física / Ola 4 (Parte B)** | **5** | — | 1 alto (`A8-03`), 3 medios (`A1-01` aviso visual, `A3-02`, `A4-01`), 1 bajo (`A4-05`), más `A1-08` (sin puntaje, Windows) |
| **Bloqueados externos (GitHub Support / edición PR)** | **6** | — | 1 alto (`A6-01`), 2 medios (`A6-02`, `A6-03`), 3 bajos (`A6-04`, `A6-07`, `A6-08`) |
| **Decisiones vigentes del dueño (sin cambio en código)** | **2** | — | `A9-D50` (bajo), `A5-D1` (sin puntaje) |

- **Puntaje estricto cubierto en código y pruebas:** **220 / 250 puntos (`88.0 %`)**, sin acreditar puntos por hallazgos parciales ni por bloques externos/hardware físico. *(112 + 4 + 5 + 1 [A1-08] + 6 + 2 = 130 hallazgos).*
- **Estado `decidido, por revisar`:** **`A9-05`** queda explícitamente marcado como **`decidido, por revisar`** (regla acordada en el diseño e implementación de `3F PR 1`). Ver también la lista consolidada de pendientes de revisión en [el plan](../plan.md).

---

## 2. Inventario completo de los 130 hallazgos canónicos

Estados usados:
- **Cubierto**: resuelto y verificado en código fuente y pruebas automatizadas de `origin/main` (`4ef59b99`) o Android `v0.5.13` (`ab7e3b4`).
- **Cubierto (despliegue pendiente)**: código y pruebas listos; requiere activación/verificación física en la tienda (TLS/Wi-Fi, respaldos reales o Windows de tienda).
- **Parcial (código pendiente)**: parte del grupo o del arreglo quedó en `main`, pero conserva sub-puntos locales sin cubrir.
- **Pendiente en tienda / Ola 4**: depende de hardware real (impresora, Windows de caja, medición bajo carga real) o se difirió explícitamente a Ola 4 / Parte B.
- **Bloqueado externo**: el código y los documentos de `main` ya están limpios (`#319` y app `#39`), pero faltan acciones fuera del código (solicitud a GitHub Support y edición de 3 cuerpos de PR viejos por el dueño).
- **Decisión del dueño**: comportamiento confirmado sin cambio en código.

### 2.1 Hallazgos Delta (contagio con #304)

| ID | Grav. | Estado | Evidencia en `main` |
|---|---|---|---|
| **AD-01** | **alto** | **Cubierto** | `#324` (`1B`), `#355` (`2A`), `#365` (`2G1`): `ApiCentralDeLaTienda.cs`, `SeguridadCajas.cs`, `CentralConfiguracion.razor`, `EnlazarConElCentralTests.cs`, `CentralEnLaCajaTests.cs` (PIN obligatorio al enlazar, solo ventana principal, `http://` acotado a NetBird/local, `https://`, tarjeta/aviso y `Central:Activo` apagado de fábrica). |
| **AD-02** | bajo | **Cubierto** | `#324` (`1B`): `Configuracion.razor`, `CentralConfiguracion.razor`, `BaseDeDatos.cs` (tarjeta «Central» oculta cuando `Central:Activo` es falso; arranque bloqueado si faltan disparadores con enlace activo). |

### 2.2 Área 0 · Reglas y documentos

| ID | Grav. | Estado | Evidencia en `main` |
|---|---|---|---|
| **A0-01** | medio | **Cubierto** | Puente PR 3 (`d7e79348`): un solo `InterruptorConEleventa` reemplaza los dos interruptores anteriores en `ApiInterruptor.cs`, `InterruptorConEleventa.cs`, `InterruptorApiTests.cs`, `InterruptorEnPantallaTests.cs`. |
| **A0-03** | medio | **Cubierto** | `#352` (`1E`): `docs/guia-sucursal-2.md` actualizada al turno propio del POS. |
| **A0-02** | bajo | **Cubierto** | `#354` (`2D`): `RegistroAgregarInventario.cs`, `RegistroCatalogo.cs`, `ApiControl.cs` ocultan montos de costo en la bitácora sin «Ver costos». |

### 2.3 Área 1 · Teclado y foco

| ID | Grav. | Estado | Evidencia en `main` |
|---|---|---|---|
| **A1-01** | medio | **Pendiente en tienda / Ola 4** | Lo mínimo («no se usa y se anota» en `LectorPorPuerto.cs` y `EntregaDelLector.cs`) ya existe; queda para Ola 4 / Parte B el aviso visible en pantalla al volver al frente tras escanear en segundo plano. |
| **A1-02** | medio | **Cubierto** | `#415` (`3A antes`): `PantallaVenta.razor`, `CobroConTecladoTests.cs` (`F1` y `F2` cobran solo si se entró con `F12`). |
| **A1-03** | medio | **Cubierto** | `#415` (`3A antes`): `PantallaVenta.razor`, `CobroConTecladoTests.cs` (`Esc` en cobro limpia formas de pago agregadas en ese cobro). |
| **A1-04** | medio | **Cubierto** | `#428` (`3B`): `Inventario.razor`, `Compras.razor`, `Ordenes.razor`, `Sugerido.razor`, `ConteoCompleto.razor`, `Traspasos.razor`, `InventarioListasTecladoTests.cs`. |
| **A1-05** | medio | **Cubierto** | `#428` (`3B`): `Compras.razor`, `Ordenes.razor`, `InventarioListasTecladoTests.cs` (`Enter` y flechas en listas). |
| **A1-06** | medio | **Cubierto** | `#436` (`3A después`): `src/PapeleriaPos.Interfaz/wwwroot/caja.js` (`imprimirMarco` devuelve foco con `afterprint`), `tests/PapeleriaPos.Pruebas/Interfaz/CajaJs/prueba-caja.mjs`. |
| **A1-07** | medio | **Cubierto** | `#436` (`3A después`): `caja.js` (retención de `Tab` dentro de `.fondo-ventana .ventana`), `Ventana.razor` (`role="dialog"`, `aria-modal="true"`), `VentaYTeclado3ADespuesTests.cs`. |
| **A1-08** | *por comprobar* | **Pendiente en tienda / Ola 4** | `MainWindow.xaml.cs` / `HerramientasDeWindows.cs`: requiere confirmación física en Windows con `Alt+Tab` (Parte B). |
| **A1-09** | bajo (grupo) | **Parcial (código pendiente)** | Ver sección 3: ya cubiertos en código el escaneo con panel `F7`/`F8` abierto (`PantallaVenta.razor:3959-3981` `EscaneoConPanelAsync`, avisa sin descartar en silencio), el acceso de dueño con turno ajeno abierto (`TurnoDeOtro.razor:55-67`, ofrece «Productos e inventario, sin cortar», «Reportes, sin abrir turno» y «Volver» además del corte), `Esc` en subpaneles de `F2` y retención en familia al borrar filtros (`#436`). Quedan pendientes: atajos en `AvisoImpresion.razor:17-65` (cuidando no chocar con búsqueda por nombre), estado `_ultimo` tras `Ctrl+U` (`PantallaVenta.razor:886-894`) y protección general de teclas rápidas entre pantallas en `caja.js`. |

### 2.4 Área 2 · Pantalla de la caja

| ID | Grav. | Estado | Evidencia en `main` |
|---|---|---|---|
| **A2-01** | medio | **Cubierto** | `#328` (`1F`): `caja.css` (tarjetas compactas en `F2`), `F2ConTecladoTests.cs`, `TarjetasDelContadorEnF2Tests.cs`. |
| **A2-02** | medio | **Cubierto** | `#328` (`1F`): `caja.css` (contraste de tarjeta elegida en `F2`). |
| **A2-03** | medio | **Cubierto** | `#436` (`3A después`): `EstadoCaja.razor:136` (`CadaCuanto = 15 s`), `PantallaVenta.razor:1349-1350` (refresco al volver a Venta). |
| **A2-04** | medio | **Cubierto** | `#415` (`3A antes`): `PantallaVenta.razor:7791-7797` (aviso de impresiones pendientes de toda la sucursal en «Salir»), `CobroConTecladoTests.cs`. |
| **A2-05** | medio | **Cubierto** | `#436` (`3A después`): `PantallaVenta.razor:2409-2421` (`TiempoEspera`, `EsperaLarga`), `caja.css`, `EsperaConNombreTests.cs`. |
| **A2-06** | bajo | **Cubierto** | `#436` (`3A después`): `TicketsEnEspera.cs:198-226` (`NombresCortos`), `FilaTicket.razor`, `VentaYTeclado3ADespuesTests.cs`. |
| **A2-07** | bajo (grupo) | **Parcial (código pendiente)** | Cubierto: prioridad visual de chips en `caja.css:685-702`. Intencional según `docs/propuesta-interfaz.md` («Caja principal y secundarias»): el chip «Servicio aquí» en `IsLoopback` sin simulación se mantiene para reinicios breves (`EstadoCaja.razor:196-202`). Quedan pendientes en código: cambiar la barra inferior `<footer class="vn-teclas">` en el cobro (`PantallaVenta.razor:950`) y posición del aviso del lector por puerto. |

### 2.5 Área 3 · Estabilidad, integridad y pruebas

| ID | Grav. | Estado | Evidencia en `main` |
|---|---|---|---|
| **A3-01** | medio | **Cubierto** | Ola 2J (`#353`..`#409`): `.github/workflows/prueba.yml` levanta Firebird en el trabajo de Linux y corre la suite completa del puente. |
| **A3-02** | medio | **Pendiente en tienda / Ola 4** | `ImpresoraWindows.cs` / `ColaDeImpresion.cs`: lectura real de cola de impresora térmica en Windows de sucursal 2 diferida a Parte B. |
| **A3-03** | medio | **Cubierto** | `#356` (`2F`): `Program.cs` (código de salida distinto de 0 cuando falla un trabajo de fondo), `instalacion/instalar-servicio.ps1` (`failureflag`). |
| **A3-50** | medio | **Cubierto** | `#358` (`2B`): `RegistroCaja.cs`, `Contingencia.cs` (alias del folio impreso al subir venta ya cobrada en línea). |
| **A3-51** | medio | **Cubierto** | `#358` (`2B`) + `#361` (`2C`): `RegistroCaja.cs`, `RegistroCredito.cs` (revisión dentro de la misma transacción contra corte Z), `BandejaRevisadaTests.cs`. |
| **A3-53** | medio | **Cubierto** | `#358` (`2B`, D7): `Folios.PrincipalSinConexion`, `RegistroCaja.cs:960-967` (la caja principal usa letra propia al cobrar sin conexión). |
| **A3-04** | bajo | **Cubierto** | `#426` (`3G después`): `VentanitaDeHerramienta.cs`, `VentanitaDeHerramientaTests.cs` (libera navegador WebView2 al cerrar). |
| **A3-05** | bajo (grupo) | **Cubierto** | `#426` (`3G después`): `Contingencia.cs`, `ClienteCaja.cs`, `AlmacenLocal.cs`, `BaseDeDatos.cs`, `ExcelDeProductos.cs`, `LibroExcel.cs`, `TareasDeFondo.cs` (topes WAL/miniaturas, latido, manejo de cancelación y memoria). |
| **A3-54** | bajo (grupo) | **Cubierto** | `#358` (`2B`) + `#361` (`2C`) + `#369` (`2G2`): idempotencia de entradas/salidas, validación de pendientes al quitar PC (`ApiCajas.cs`) y retención ante errores no de red en la cola (`BandejaConLatidoTests.cs`). |

### 2.6 Área 4 · Rendimiento

| ID | Grav. | Estado | Evidencia en `main` |
|---|---|---|---|
| **A4-01** | medio | **Pendiente en tienda / Ola 4** | Decisión D15 fijó meta práctica en ~500 MB priorizando CPU; medición real bajo carga pendiente en tienda (Parte B). |
| **A4-02** | bajo | **Cubierto** | `#426` (`3G después`): limpieza de ruta/consulta innecesaria en `RegistroCaja.cs`. |
| **A4-03** | bajo (grupo) | **Cubierto** | `#426` (`3G después`): `CatalogoEnMemoria.cs` (búsqueda puntual), `RegistroConteoCiclico.cs` y limpieza de lecturas redundantes en peticiones. |
| **A4-04** | bajo (grupo) | **Cubierto** | `#426` (`3G después`): `src/PapeleriaPos.Herramientas/Program.cs`, `Simulador/Guion.cs`. |
| **A4-05** | bajo | **Pendiente en tienda / Ola 4** | `SincronizacionEleventa.cs:259-260` sigue cargando catálogo con seguimiento hasta medir tiempos reales en la tienda (Parte B). |

### 2.7 Área 5 · Celular (POS y app Android)

| ID | Grav. | Estado | Evidencia en `main` |
|---|---|---|---|
| **A5-01** | **crítico** | **Cubierto** | POS `#325`, `#337`; Android `#44` (`v0.5.10`/`v0.5.11`): `ApiCaja.YaCobradaAsync`, `Cobro.kt`, `UnSoloCobroTest`, `ContraElPosTest`. |
| **A5-02** | **alto** | **Cubierto** | POS `#325`, Android `#44`: conservar escaneos añadidos mientras «Cobrar» está en curso. |
| **A5-03** | medio | **Cubierto** | POS `#325`, Android `#44`: `MandarConteo` conserva lista si se interrumpe el envío o falta espacio. |
| **A5-04** | medio | **Cubierto** | POS `#418` (`3E1`), Android `#49` (`v0.5.13`): `ApiTicketsDelCelular.cs`, `Mandar.kt`, `MandarConteo.kt`, `TicketsDelCelularTests`, `MandarTest`, `MandarConteoTest` (lotes >200 y >500 con Id determinista). |
| **A5-05** | medio | **Cubierto** | POS `#418` (`3E1`), Android `#49` (`v0.5.13`): `Transporte.cs`, `SeguridadCajas.cs`, `ClienteCaja.kt`, `VersionCelularApiTests`, `VersionAcuerdoTest`. |
| **A5-09** | medio | **Cubierto** | Android `#50` (`v0.5.13`): `Copia.kt`, `PantallaPrincipal.kt`, verificador muestran hora y refrescan copia al volver al frente. |
| **A5-O02** | medio | **Cubierto** | Android `#49` (`v0.5.13`): `Analizador.kt` (`confirmador.pausar()`), `AnalizadorPausaTest`. |
| **A5-O04** | medio | **Cubierto** | POS `#422` (`3E2`): `ApiConteosDelCelular.cs`, `ConteosDelCelular.razor`, `ConteosDelCelularTests`, `ConteosDelCelularEnLaCajaTests`. |
| **A5-06** | bajo | **Cubierto** | Android `#50` (`v0.5.13`): `HojaCobrar.kt`, `Cobro.kt`, `HojaCobrarTest` (solo efectivo en `pilotoEleventa`). |
| **A5-07** | bajo | **Cubierto** | Android `#50` (`v0.5.13`): `LlaveCifrada.kt`, `AlmacenAlta.kt`, `LlaveCifradaTest` (reintentos ante falla pasajera del Android Keystore sin borrar la llave). |
| **A5-10** | bajo | **Cubierto** | Android `#50` (`v0.5.13`): `Conexion.kt` (`ConnectivityManager.NetworkCallback` + `ACCESS_NETWORK_STATE`), `ConexionTest`. *(Nota aparte: primer latido fallido tras volver de segundo plano espera al siguiente tick en `Conexion.kt`, anotado en `docs/plan.md`).* |
| **A5-11** | bajo | **Cubierto** | Android `#50` (`v0.5.13`): `Copia.kt`, `AlmacenCopia.kt` (`existencias.json` delta parcial), `CopiaTest`. |
| **A5-12** | bajo | **Cubierto** | Android `#50` (`v0.5.13`): `ContratoSinPosTest`, `ContraElPosTest`. |
| **A5-O05** | bajo (grupo) | **Cubierto** | Android `#50` (`v0.5.13`): `CausaDeRed.kt`, `PantallaConexion.kt`, `DiagnosticoTest`. |
| **A5-D1** | *decisión* | **Decisión del dueño** | Vigente según diseño (R-D1): el celular cobra sobre turno abierto; se retoma solo si llegan más celulares propios. |

### 2.8 Área 6 · Datos reales, seguridad y privacidad

| ID | Grav. | Estado | Evidencia en `main` |
|---|---|---|---|
| **A6-01** | **alto** | **Bloqueado externo** | Limpieza en `main` de ambos repositorios completa (`#319` y Android `#39`); falta enviar solicitud a GitHub Support y editar 3 cuerpos de PR viejos (`A6-02`..`04`, `07`, `08`). |
| **A6-10** | **alto** | **Cubierto** | `#355` (`2A`: PIN para usuarios/equipo/central, freno por cuenta, permiso de actualización) + `#365` (`2G1`: sesión por usuario con vencimiento atada a caja en `SesionDelCircuito.cs`, `PinDeQuienEntro.razor`, `ClienteCaja.RedCifrada.cs`) + Android `#47`/`v0.5.13`. |
| **A6-02** | medio | **Bloqueado externo** | Referencias viejas de PR en GitHub: pendiente pedido a GitHub Support. |
| **A6-03** | medio | **Bloqueado externo** | Commits huérfanos `#303`/`#304`: pendiente pedido a GitHub Support. |
| **A6-05** | medio | **Cubierto** | `#319` (POS) y `#39` (Android): documentos y pruebas de `main` limpios. |
| **A6-11** | medio | **Cubierto** | `#355` (`2A`) + `#365` (`2G1`): `ApiContingencia.cs`, `CopiaDeLaCaja.cs`, `CopiaDelCelularTests.cs` (sin hashes ni datos privados en copia del celular ni PIN de quien administra en copia secundaria). |
| **A6-12** | medio | **Cubierto (despliegue pendiente)** | `#365` (`2G1`) + `#369` (`2G2`) + Android `#47` (`v0.5.13`): `LlaveFijada.cs`, `AltaCifrada.cs`, `EstrenoDeLaLlave.cs`, `RedSinCifrar.razor`, `LlaveFijada.kt` (TLS con certificado propio fijado + transición cerrada por llave/plazo). Falta actualizar PCs reales y activar/comprobar Wi-Fi en tienda (D2). |
| **A6-13** | medio | **Cubierto** | `#365` (`2G1`): `CuentaDeWindows.cs`, `CajaDeLaCuenta.cs`, `MainWindow.xaml.cs`, `instalacion/instalar-pc.ps1` (llave cifrada por cuenta de Windows y carpeta de datos de la caja protegida). |
| **A6-14** | medio | **Cubierto** | `983ea693` (`3G1`): `BaseDeDatos.cs`, `ImpresionesDelPos.cs`, `PaginasLibres.cs`, `LoBorradoEnCerosTests.cs` (sobrescritura/limpieza de páginas libres al purgar miniaturas). |
| **A6-15** | medio | **Cubierto** | `983ea693` (`3G1`): `TrabajoImpresion.cs`, `TareasDeFondo.cs`, `NombresDeDocumentosViejosTests.cs` (neutralización de nombres viejos). |
| **A6-16** | medio | **Cubierto** | `983ea693` (`3G1`): `JuntarDatosDelPiloto.cs`, `PaqueteSinDatosDeClientesTests.cs` (paquete de soporte sin clientes, proveedores ni crédito). |
| **A6-18** | medio | **Cubierto** | `#355` (`2A`) + `#365` (`2G1`): `IntentosPorAparato.cs`, `Usuario.cs`, `FrenoDeLaCuentaTests.cs` (freno por cuenta de usuario y PIN largo para administración). |
| **A6-04** | bajo | **Bloqueado externo** | Historial de edición del cuerpo de PR `#303`: pedido a GitHub Support. |
| **A6-06** | bajo | **Cubierto** | `#319`: eliminado del árbol de `main`. |
| **A6-07** | bajo | **Bloqueado externo** | Documento limpio en `#319`; faltan cuerpos de `#139` y `#161` en GitHub. |
| **A6-08** | bajo | **Bloqueado externo** | Documento limpio en `#319`; falta cuerpo `#23` y decisión sobre metadatos históricos. |
| **A6-09** | bajo | **Cubierto** | `#319`. |
| **A6-17** | bajo | **Cubierto** | `#365` (`2G1`): `SeguridadCajas.cs` y rutas de `localhost` endurecidas (no abre administración sin PIN/sesión). |
| **A6-19** | bajo (grupo) | **Parcial (código pendiente)** | Cubiertos: `/api/estado` restringido y huella de tienda (`#420`, `ApiCajas.cs`, `CajasEnRedApiTests.cs`), no registrar usuario en fallo de PIN (`983ea693`, `UsuarioEscritoAlFallarElPinTests.cs`), `/turnos/{id}/efectivo` protegido (`#354`) y PDF de trámites limpiado al cerrar (`983ea693`, `PdfDeDescargasAlAbrirTests.cs`). Quedan pendientes: firma en archivo de traspasos (`ApiTraspasos.cs:49-53`, módulo provisional) y observación en Parte B de trabajos impresos con caja cerrada (`src/Impresiones/PapeleriaPos.Impresiones.Windows/AgenteImpresion.cs:166-188`: `TrabajoDeLaCola.Decidir` con `salioSinVerlo` y `_cliente.DeleteJob`). |

### 2.9 Área 8 · Impresiones

| ID | Grav. | Estado | Evidencia en `main` |
|---|---|---|---|
| **A8-03** | **alto, por confirmar** | **Pendiente en tienda / Ola 4** | `PageAuditor.cs`: requiere observación física en impresora Epson WF-6590 / L5590 sin papel (Parte B). |
| **A8-01** | medio | **Cubierto** | `7da97266` (`3D1`): `RegistroImpresiones.cs`, `RegistroServiciosDeImpresion.cs`, `RegistroCotizaciones.cs`, `CambiosMientrasSeCobraTests.cs`. |
| **A8-02** | medio | **Cubierto** | `#354` (`2D`, D5): `RegistroServiciosDeImpresion.cs` aplica piso de costo promedio y registra en bitácora al marcar `S`. |
| **A8-04** | medio | **Cubierto** | `#419` (`3D2`): `Calibrator.cs`, `ServicioImpresora.cs`, `CorreccionesAuditoriaImpresionesTests.cs`. |
| **A8-05** | medio | **Cubierto** | `#419` (`3D2`): `ConfiguracionImpresora.razor`, `CostosDeImpresora.cs`, `CorreccionesAuditoriaImpresionesEnLaCajaTests.cs`. |
| **A8-06** | bajo (grupo) | **Cubierto** | `#419` (`3D2`): `RegistroImpresiones.cs`, `VigilanciaImpresora.cs`, `ImpresionesPorPeriodo.razor`, `ColasDeEstaPc.razor`. |
| **A8-07** | bajo | **Cubierto** | `7da97266` (`3D1`): `ReporteImpresionesPorPeriodo.cs`, `ImpresionesPorPeriodo.razor`, `ExcelDeImpresiones.cs`, `CuadreDeImpresionesConElCorteTests.cs`. |

### 2.10 Área 9 · Control, permisos y merma

| ID | Grav. | Estado | Evidencia en `main` |
|---|---|---|---|
| **A9-01** | **alto** | **Cubierto** | `#358` (`2B`): `RevisionDeLaBandeja.cs`, `RegistroCaja.cs`, `BandejaRevisadaTests.cs` (D3: lo que sube sin permiso entra marcado `PorRevisar`). |
| **A9-51b** | **alto** | **Cubierto** | `#361` (`2C`, D4): `RegistroDevoluciones.cs`, `DevolverCancelar.razor`, `DevolucionesYTransferenciasTests.cs`, `DevolverYVerificarConTecladoTests.cs`, `TransferenciasYDevolucionesApiTests.cs`. |
| **A9-02** | medio | **Cubierto** | `#358` (`2B`): `RevisionDeLaBandeja.cs` (lista cerrada de acciones válidas desde bandeja), `BandejaRevisadaTests.cs`. |
| **A9-03** | medio | **Cubierto** | `#358` (`2B`): `RevisionDeLaBandeja.cs` revisa permiso de artículo común también al subir de bandeja. |
| **A9-04** | medio | **Cubierto** | `29b3e1e3` (`3F1`): `AjustesMermas.razor`, `Bitacora.cs`, `AutorizacionAlGastarlaTests.cs`. |
| **A9-05** | medio | **Cubierto · `decidido, por revisar`** | `29b3e1e3` (`3F1`): `Permisos.cs`, `RegistroCaja.cs`, `ConAutorizacionSoloConVentanaTests.cs` (los 22 permisos que admiten «Con autorización» requieren ventana/autorización explícita; criterio marcado **`decidido, por revisar`** con el dueño). |
| **A9-06** | medio | **Cubierto** | `#365` (`2G1`) + `#369` (`2G2`): `Contingencia.Firma.cs`, `CopiaDeLaCaja.cs` (copia firmada y sin credenciales administrativas para decisiones sin conexión). |
| **A9-50** | medio | **Cubierto** | `#354` (`2D`, D6): `RegistroCorteDelDia.cs`, `AvisosArriba.razor` (bloque «Para revisar hoy» y avisos en «!» en vez de depender de Telegram). |
| **A9-51** | medio | **Cubierto** | `#361` (`2C`, D4): `RegistroDevoluciones.cs` acumula devoluciones previas del mismo ticket en el tope del cajero. |
| **A9-52** | medio | **Cubierto** | `#354` (`2D`): permiso y registro en bitácora al marcar «No vendida». |
| **A9-53** | medio | **Cubierto** | `#354` (`2D`): `RegistroConteoCiclico.cs` aplica reglas de quién revisa/autoriza el conteo del día. |
| **A9-54** | medio | **Cubierto** | `#354` (`2D`): `RegistroCorteDelDia.cs`, `ApiControl.cs` ocultan monto esperado con tope de efectivo. |
| **A9-56** | medio | **Cubierto** | `#427` (`2533e33b`): `RegistroCorteDelDia.cs`, `CorteCaja.razor`, `Reportes.razor`, `PartidasDelCorte.cs`, `CuadrePuenteEnCorteTests.cs`, `CuadreCorteConEleventaTests.cs`, `CuadreEleventaPantallaTests.cs`. |
| **A9-07** | bajo | **Cubierto** | `29b3e1e3` (`3F1`): `ApiCaja.cs`, `ClienteCaja.cs` (ruta con verificación de permiso). |
| **A9-08** | bajo | **Cubierto** | `29b3e1e3` (`3F1`): `ApiImpresiones.cs`, `ServicioControl.cs`, `AutorizacionAlGastarlaTests.cs`. |
| **A9-09** | bajo (grupo) | **Cubierto** | `29b3e1e3` (`3F1`): `Permisos.cs`, `ConfiguracionImpresora.razor`, `ApiControl.cs` (permisos separados correctamente y retiro de ruta vieja sin uso). |
| **A9-10** | bajo (grupo) | **Cubierto** | `29b3e1e3` (`3F1`, autorizaciones ligadas) + `#423` (`3F2`: `20261213035642_HuellaEnLaBitacora.cs`, `Bitacora.cs`, `RegistroCorteDelDia.cs`, `IntegridadBitacoraYCorteTests.cs`, `BitacoraYCorteIntegridadPantallaTests.cs`). |
| **A9-55** | bajo | **Cubierto** | `#361` (`2C`): `ReportesDeVentas.cs` resta la devolución a quien la realiza. |
| **A9-57** | bajo (grupo) | **Cubierto** | 5 de 6 sub-puntos resueltos en código directo y 1 cubierto por diseño `D3` en sincronización: tope de salidas, filtros en bitácora y alertas en «Para revisar hoy» (`#423` `3F2`, `ApiControl.cs`, `ConsultaBitacora.razor`, `RegistroCorteDelDia.cs`, `BitacoraYCorteIntegridadPantallaTests.cs`); quitar renglón sin conexión **sí** queda encolado en `Contingencia` (`ClienteCaja.cs:382-383` -> `Contingencia.cs:2014-2018` -> `RevisionDeLaBandeja.cs:54`); y lo vendido debajo del costo sin conexión se detecta al subir como `PorRevisar` sin bloquear el cobro offline (`RevisionDeLaBandeja.cs:91-97`, decisión `D3`). |
| **A9-D50** | bajo · decisión | **Decisión del dueño** | Vigente (R-B4): no pedir PIN tras unos minutos; el control se apoya en `Ctrl+U`. |

### 2.11 Área 11 · Puente con eleventa

| ID | Grav. | Estado | Evidencia en `main` |
|---|---|---|---|
| **A11-01** | medio | **Parcial (tienda pendiente)** | Aviso en POS implementado en `#388` (`LecturaEleventa.cs`, `EnvioEleventa.cs`, `SinInventarioEnLaBandejaTests.cs`, `SinInventarioEnEleventaTests.cs`, `LecturaQueAvisaTests.cs`); falta observar en tienda sobre el eleventa de ensayo cómo reacciona ante existencia negativa (Parte B). |
| **A11-02** | medio | **Cubierto** | `#371` (`2E2`, D12): `EnvioVentasEleventa.cs`, `RegistroSugerido.cs` incorpora ventas de eleventa al historial del POS. |
| **A11-03** | medio | **Cubierto** | Puente PR 3 (`d7e79348`): `InterruptorConEleventa.cs`, `LecturaEleventa.cs` (aviso de cambios en eleventa), `InterruptorEnPantallaTests.cs`. |
| **A11-50** | medio | **Cubierto** | `#357` (`2E1`): `DevolucionesConEleventa.cs`, `LecturaEleventa.cs`. |
| **A11-51** | medio | **Cubierto** | `#357` (`2E1`): `EnvioEleventa.cs`, `TurnoPropioEnEleventa.cs`. |
| **A11-52** | medio | **Cubierto** | `#357` (`2E1`): `EnvioVentasEleventa.cs` (aviso y espera al apagar «Escribir»). |
| **A11-53** | medio | **Cubierto** | Puente PR 3 (`d7e79348`): `InterruptorConEleventa.cs` (apagar el interruptor no descarta lo pendiente en bandeja). |
| **A11-54** | medio | **Cubierto** | `#357` (`2E1`): `LectorEleventa.cs` (comprueba versión conocida de eleventa antes de escribir). |
| **A11-55** | medio | **Cubierto** | `#357` (`2E1`): `SincronizacionEleventa.cs` (espera bandeja antes de conteo; además regla operativa 3.9 en guía de recorrido). |
| **A11-56** | medio | **Cubierto** | `#427` (`2533e33b`): `RegistroCorteDelDia.cs`, `CuadreEnLaConsola.cs`, `CuadrePuenteEnCorteTests.cs`, `CuadreCorteConEleventaTests.cs`. |
| **A11-04** | bajo | **Cubierto** | `#357` (`2E1`): `DevolucionesConEleventa.cs` (sin límite fijo de 31 días). |
| **A11-57** | bajo | **Cubierto** | `#357` (`2E1`): `LecturaEleventa.cs`, `EnvioEleventa.cs` (comparación de reloj con eleventa). |
| **A11-58** | bajo (grupo) | **Cubierto** | `#357` (`2E1`): paginación/purga de bandeja, índices, detección de caja borrada y huella de restauración al leer. |

### 2.12 Área 12 · Instalación, actualizaciones y respaldos

| ID | Grav. | Estado | Evidencia en `main` |
|---|---|---|---|
| **A12-02** | **alto** | **Cubierto** | `#326`, `#344`, `#346`, `#425` (`1C` + M10c): `BaseDeDatos.cs`, `BaseContraApagones.cs`, `RestauracionDeRespaldos.cs`, `Remanentes1Cy1DTests.cs` (respaldo antes de migrar, techo de fallas, conservación de `pos.db.danada`). |
| **A12-03** | **alto** | **Cubierto (despliegue pendiente)** | `#323`, `#342`, `#345`, `#347`, `#348`, `#425` (`1D` + M10c): `instalacion/actualizar.ps1`, `instalacion/restaurar.ps1`, `.github/instalacion/migracion.ps1`, `Remanentes1Cy1DTests.cs`; falta verificación física en Windows de la tienda. |
| **A12-04** | **alto** | **Cubierto (despliegue pendiente)** | `#329` (`1C`) + `#359` (`2F` D8): `TareasDeFondo.cs` (`Respaldos:SegundaCarpeta` y verificación de lectura) + `EstadoCaja.razor:173-178` (retira promesa falsa de respaldo en la nube). Falta activar carpeta hacia Google Drive en la tienda y verificar restauración de ensayo (D8). |
| **A12-01** | medio | **Cubierto** | `#323` (`1D`): `ActualizacionPrueba.cs:97-105` acepta solo corridas de `workflow_dispatch` o etiquetas `prueba-*` del propio repositorio (en tienda, solo `main`). |
| **A12-05** | medio | **Cubierto** | `#326` (`1C`): `BaseDeDatos.cs` rechaza arrancar si la base tiene migraciones más nuevas desconocidas. |
| **A12-06** | medio | **Cubierto** | `#356` (`2F`): `TareasDeFondo.cs`, `Respaldos.cs`, `ApiCaja.cs`, `RespaldoCadaHoraTests.cs` (respaldos cada hora en horario y herramienta de rescate). |
| **A12-07** | medio | **Cubierto** | `#418` (`3E1`): `EstadoCaja.razor:48-54, 166-171`, `Configuracion.razor`, `Transporte.cs`, `VersionDistintaEnLaCajaTests.cs`. |
| **A12-08** | medio | **Cubierto** | `#355` (`2A`): `Configuracion.razor`, `ActualizacionPrueba.razor`, `EquipoPrueba.cs` (exige «Configuración de la tienda» y token solo lectura según D10). |
| **A12-09** | bajo (grupo) | **Cubierto** | `a` (`#329` tope 5 GB y retención, `RespaldosRelativosTests.cs` en `#425`), `b` (`#356` poda de apartados), `c` (`#356` respaldos sin WAL, `RespaldoCadaHoraTests.cs`), `d` (`#356` `BaseDeDatos.RevisionRapida` con `PRAGMA quick_check` en arranque normal en `BaseContraApagones.cs:12-20, 96, 220-224`, usando `RevisionCompleta` / `PRAGMA integrity_check` al restaurar respaldos; `BaseContraApagonesTests.cs`), `e` (`ActualizacionPrueba.razor` actualizado), `f` (`ActualizacionPrueba.cs:111-118` filtra corridas de tienda con `event=workflow_dispatch&branch=main` y lee `artifacts?per_page=100` para que los PR no desplacen las últimas 30 corridas), `g` (`instalacion/juntar-datos-piloto.ps1` + `#434`/`#437`). |

### 2.13 Área 13 · Dinero, compras y facturas

| ID | Grav. | Estado | Evidencia en `main` |
|---|---|---|---|
| **A13-01** | medio | **Cubierto** | `#361` (`2C`, D4): `VerificarTransferencias.razor`, `RegistroCredito.cs` (nunca desaparecen mientras sigan por verificar y avisan a los 2 días). |
| **A13-02** | medio | **Cubierto** | `6c12baee` (`3C1`, D13): `DevolucionConPromocion.cs`, `DevolverCancelar.razor`, `DevolucionConPromocionTests.cs`. |
| **A13-50** | medio | **Cubierto** | `a7ddbc6f` (`3C2`): `RegistroCompras.cs`, `CompraAbierta.razor`, `CierreDeCompraIdempotenteTests.cs`. |
| **A13-51** | medio | **Cubierto** | `a7ddbc6f` (`3C2`): `FacturasQueSeSustituyen.cs`, `LectorCfdi.cs`, `RegistroFacturas.cs`, `FacturasSustitutasTests.cs`. |
| **A13-52** | medio | **Cubierto** | `2de94afb` (`3C después`): `RegistroCompras.cs`, `RegistroFacturas.cs`, `PrecisionCostosComprasTests.cs`. |
| **A13-53** | medio | **Cubierto** | `2de94afb` (`3C después`): `LectorNotaPdf.cs`, `RegistroCompras.cs`, `DocumentoProveedorTests.cs`. |
| **A13-03** | bajo | **Cubierto** | `#361` (`2C`): `RegistroCaja.cs` (candado/transacción al verificar o rechazar transferencia). |
| **A13-04** | bajo | **Cubierto** | `2ee6a692` (`3C5`): `RegistroAperturas.cs`, `AbrirPaquete.razor`, `AbrirPaqueteConEleventaTests.cs` (idempotencia por Id). |
| **A13-05** | bajo (grupo) | **Cubierto** | `#361` (`2C`) + `#354` (`2D`): ajuste de corte con transferencia rechazada/fecha de rechazo, devolución completa sobre fiado y confirmación al rechazar. |
| **A13-54** | bajo | **Cubierto** | `2de94afb` (`3C después`): `Kardex.cs`, `KardexTests.cs` (entrada a costo 0 no contamina costo promedio posterior). |
| **A13-55** | bajo | **Cubierto** | `f579d0db` (`3C4`): `RegistroCorteDelDia.cs`, `CorteCaja.razor`, `Reportes.razor`, `EfectivoDelDiaTests.cs`, `EfectivoDelDiaEnPantallaTests.cs`. |
| **A13-57** | bajo (grupo) | **Cubierto** | `2de94afb` (`3C después`) + `#354` (`2D`): flete/retenciones en costos, concurrencia de facturas, costo de devolución «dañada» y desglose de abonos con tarjeta. *(Decisión sobre si el flete entra al costo sigue marcada «por revisar» con el dueño).* |

---

## 3. Brechas locales aún pendientes en `origin/main` (`4ef59b99`)

Además de los elementos diferidos a hardware físico de tienda / Parte B (`A1-01` visual, `A1-08`, `A3-02`, `A4-01`, `A4-05`, `A8-03`, `A11-01` observación en eleventa) y de los bloqueados en GitHub (`A6-01`..`04`, `07`, `08`), la verificación directa del árbol dejó identificadas estas brechas concretas de código/configuración local:

1. **`A1-09` (sub-puntos restantes de teclado y flujo en `AvisoImpresion.razor` / `PantallaVenta.razor` / `caja.js`):**
   - `AvisoImpresion.razor:17-18, 36-45, 64-65`: «Reintentar», «No imprimirlo» y «Verlo en pantalla» no tienen atajo de teclado *(en `PantallaVenta`, letras sueltas chocarían con la búsqueda por nombre en el cuadro de captura)*.
   - `PantallaVenta.razor:886-894` (`_ultimo`): tras cambiar de usuario con `Ctrl+U` y regresar al mismo turno abierto, el panel vuelve a decir «Todavía no hay ventas en este turno.» porque `_ultimo` vive solo en memoria de la vista.
   - Protección general de teclas rápidas al cambiar de vista (fuera de modal, subpaneles `F2` e impresión de marco resueltos en `#436`).
   - *(Ya cubiertos y verificados en código: `EscaneoConPanelAsync` en `PantallaVenta.razor:3959-3981` avisa con `NoEntro` y `AvisarEnElPanel` al escanear con `F7`/`F8` abierto sin descartar en silencio; y `TurnoDeOtro.razor:55-67` ya ofrece «Productos e inventario, sin cortar», «Reportes, sin abrir turno» y «Volver» antes de `CorteCaja.razor`).*
2. **`A2-07` (sub-puntos restantes en `PantallaVenta.razor` / `EstadoCaja.razor`):**
   - `PantallaVenta.razor:950`: la barra inferior `<footer class="vn-teclas">` no cambia al entrar al panel de cobro.
   - Posición del aviso del lector por puerto frente al cuadro de captura.
   - *(Ya cubierto: prioridad visual de chips en `caja.css:685-702`; y `EstadoCaja.razor:196-202` conserva `Servicio aquí` en `IsLoopback` sin simulación de forma intencional conforme a `docs/propuesta-interfaz.md` para reinicios breves de actualización).*
3. **`A6-19` (sub-puntos restantes):**
   - `ApiTraspasos.cs:49-53`: el archivo de traspasos provisional no va firmado (se retira con el central).
   - `AgenteImpresion.cs:166-188`: trabajos impresos con la caja cerrada (`TrabajoDeLaCola.Decidir` con `salioSinVerlo` y `_cliente.DeleteJob`) pendientes de Parte B.
4. **App Android `Conexion.kt` (`docs/plan.md`):** al volver del segundo plano, si el primer latido falla por conexión vieja cerrada, espera al siguiente intervalo (~30 s) en vez de reintentar ese `GET` de inmediato (`Por hacer` en `docs/plan.md`).
5. **Central Paso 8 / `P6` — ya en `main` (`#439`, `4ef59b99`), solo falta despliegue externo (Paso 9):** `instalacion/central/` (`instalar-central.sh`, `papeleria-central-ctl`, `actualizar-central.sh`, `restaurar-central.sh`, `vigilar-central.sh`, `papeleria-central.service`, `central.env.plantilla`, `litestream.yml.plantilla`, `hoja-administracion.md`, `reponer-contrasena.md`, `README.md`) y `InstalacionCentralTests.cs` ya quedaron fusionados en `main`. Solo resta el despliegue físico y medición en la VM ARM64 real de Oracle Cloud + NetBird + TLS y el encendido en el Paso 9 (`Central:Activo` / `Central:Panel`).

---

## 4. Ampliación posterior al informe: Puente, Central, Panel, F2, M10c y Temporada

| Frente | Estado en `origin/main` (`4ef59b99`) y Android (`v0.5.13`) |
|---|---|
| **Terminación del puente (PR 1–5)** | **Fusionado en `main`:** PR 1 (`#413`, nombre propio y `MoverVariante`), PR 2 (`#414`, `BandejaDelCatalogo`), PR 3 (`d7e79348`, `InterruptorConEleventa`, cubre `A0-01` y `A11-53`), PR 4 (`#434`, `AbrirPaqueteConEleventa`), PR 5 (`#437`, altas en eleventa aunque el interruptor esté apagado, existencia inicial, conversión de cajas y retiro de «Darlo de alta aquí»). |
| **Cuadre del puente** | **Fusionado en `main` (`#427`, `2533e33b`):** cobrado en eleventa y renglón de cuadre en corte del día (`A9-56`, `A11-56`). |
| **Central 6a–6f y tope por sucursal** | **Fusionado en `main` (`#335`, `#339`, `#349`, `#350`, `#416`):** cuadre completo, `LoQueNoDebeEstar`, `CuadreEnLaConsola.cs` y tope de subida/descarga por sucursal. |
| **Central M10c (Paso 7 + 2B + 1C/1D)** | **Fusionado en `main` (`#425`, `e4670484`):** `SimuladorCentral.cs` (`SimuladorCentralTests.cs`), `ServicioSinBase.cs` candidato 2B (`Candidato2BTests.cs`), prioridad de envío al catálogo (`EnvioCatalogoPrioridadTests.cs`) y remanentes 1C/1D (`Remanentes1Cy1DTests.cs`, `RespaldosRelativosTests.cs`). |
| **Panel del central (`P1a`–`P6`)** | **Fusionado en `main` (`#421`, `016755b6`, `#430`–`#433`, `#439` `4ef59b99`):** estructura, entrada/sesiones en `central.db`/HTTPS/antiforgery, Inicio (`P2`), Cortes (`P3`), Ventas (`P4`), Producto (`P5`) y scripts de instalación/operación ARM64 (`P6`: `instalacion/central/*` + `InstalacionCentralTests.cs`). **Pendiente externo:** despliegue/medición en la VM real de Oracle Cloud + NetBird + TLS y encendido (Paso 9). |
| **F2 miniaturas (`#440`, `aced184a`)** | **Fusionado en `main`:** separa caché de `MiniaturaChica` JPEG 120 px del caché LRU de 64 MB de originales PNG + recuperación bajo demanda en `Ctrl+Espacio` (`ClienteCaja.cs`, `MiniaturaChica.cs`, `ImpresionesPorCobrar.razor`, `PantallaVenta.razor`, `MiniaturasEnF2Tests.cs`). |
| **App Android `v0.5.13`** | **Publicado en `ab7e3b4` (`#47`, `#49`, `#50`, `#51`, `#52`):** TLS con certificado fijado y transición 2G, lotes >200/>500, acuerdo de versiones, pausa de escáner sin repetir, solo efectivo en piloto, resiliencia de Keystore, `NetworkCallback`, deltas de existencias `existencias.json`, contrato sin POS y correcciones R1/R2. |
| **Temporada vacacional** | Guía operativa creada fuera del repositorio en `Documents/TPV/guia-recorrido-tienda.md` siguiendo `plan-temporada-vacacional.md` §A4 (sin datos reales). |
