# Solo emparejar (facturas viejas, temporal)

> **Temporal.** Pedido del dueño mientras se empareja la mayoría de los productos con las claves de sus proveedores.
> Nada de lo que se hace aquí entra al inventario ni cuenta como factura recibida. Cuando ya no haga falta, se retira
> como se indica en [Para quitarla](#para-quitarla).

Está en **Inventario (F4) › Solo emparejar**, junto a «Recibir con factura». Solo la ve quien tiene el permiso
«Recibir con factura: modificar lo que llegó» en «Puede».

## Cómo se usa

1. **«Cargar los XML…»** (`Enter`): permite elegir uno o varios XML de facturas (en Windows con `Ctrl` o `Shift`; en el
   navegador con selección múltiple), hasta 10 MB por archivo. Se pueden cargar más archivos después y se suman a lo que
   ya está en pantalla.
2. El POS lee cada XML **sin guardar nada**:
   - agrupa por proveedor (por RFC; si todavía no existe en el POS, dice «proveedor nuevo: se da de alta al guardar»);
   - ignora servicios (flete, maniobra) y omite las claves que ya reconoce (solo las cuenta como «ya emparejadas»);
   - muestra cada clave pendiente una sola vez aunque aparezca en varias facturas («en 3 facturas»);
   - los archivos que no son factura XML (PDF, nota de crédito, archivo dañado) se muestran con su motivo y los demás
     continúan.
3. En cada renglón pendiente se empareja con **«Emparejar»** (escanear código o `F10` para buscar por nombre), con la
   sugerencia **«¿Es …?»** cuando se parece a un producto del catálogo, o dando de alta con **«Nuevo producto»** /
   **«Variante de…»** (con la misma ficha de «Recibir con factura», y con `Ctrl+Enter` regresa con esa clave emparejada).
4. **«Guardar lo emparejado»** (`Ctrl+Enter`): guarda en una transacción las ligas (`LigaProveedor`), el código de barras
   nuevo si la clave del proveedor es un EAN/UPC de fábrica que no estaba en el catálogo y, si el proveedor no existía,
   su alta; deja un renglón en la bitácora por proveedor sin montos.
5. `Esc` cancela el emparejamiento en curso o cierra la ficha; sin nada abierto, si hay emparejamientos sin guardar,
   pregunta **«Guardar y salir»** (`Enter`) o **«Seguir aquí»** (`Esc`).

## Qué no hace

- No mueve existencias ni escribe en el kardex.
- No toca costos, último costo con el proveedor ni claves en `ProveedoresVariantes`.
- No crea compras ni guarda los XML (`CompraDocumento`): esas facturas se pueden cargar y recibir después en «Recibir
  con factura», ya emparejadas.
- No sobrescribe una liga que ya existía.
- Nunca escribe recepciones ni existencias en eleventa (la liga es solo del POS; en «Nuevo producto», el alta de ese
  producto nuevo sí sigue el flujo normal de la ficha).

## Para quitarla

Todo está aislado en sus propios archivos y tres puntos mínimos de entrada:

- **Borrar los 6 archivos propios:**
  - `src/PapeleriaPos.Nucleo/Contratos/ContratosSoloEmparejar.cs`
  - `src/PapeleriaPos.Datos/RegistroSoloEmparejar.cs`
  - `src/PapeleriaPos.Servicio/ApiSoloEmparejar.cs`
  - `src/PapeleriaPos.Interfaz/ClienteCaja.SoloEmparejar.cs`
  - `src/PapeleriaPos.Interfaz/Componentes/SoloEmparejar.razor`
  - `docs/solo-emparejar.md`
  (y sus pruebas en `tests/PapeleriaPos.Pruebas/Servicio/SoloEmparejarApiTests.cs` y
  `tests/PapeleriaPos.Pruebas/Interfaz/SoloEmparejarEnPantallaTests.cs`).
- **Quitar las entradas mínimas:**
  - la llamada `app.MapearApiSoloEmparejar();` en `src/PapeleriaPos.Servicio/ApiFacturas.cs`;
  - el valor `SoloEmparejar` y su tarjeta en `src/PapeleriaPos.Interfaz/Paginas.cs`;
  - el `case TareaInventario.SoloEmparejar:` y `_soloEmparejar` en `src/PapeleriaPos.Interfaz/Componentes/Inventario.razor`.
- Las tablas y ligas ya guardadas se quedan en la base: «Recibir con factura» las sigue usando normalmente.
