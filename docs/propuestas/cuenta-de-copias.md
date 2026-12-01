# La bitácora de copias y de lo impreso sin PC

> **Propuesta del 2026-12-01, para revisar antes de construir.** Sale de lo que el dueño contó al revisar el #283 (el mínimo de páginas):
> en hora pico la impresora no se detiene ni un segundo; mientras salen las copias de un cliente ya se escanean las del siguiente; llega
> alguien por una sola copia, se le saca en medio y se sigue; y no hay un orden de qué impresora usar. Así, las tarjetas «Copias del panel»
> (una por racha, cuando la impresora hace una pausa de 60 s) juntan clientes y no sirven para cobrar.
>
> **Segunda versión, el mismo día.** El dueño: «me preocupa la creación de demasiadas reglas particulares, este producto descuenta esto
> y hace eso pero el otro producto no… quizá solo debería ir en el informe o bitácora». Y hay actas que se venden sin imprimirse, al mismo
> precio del servicio: descontar caras por cada ACTA vendida sería otra regla con su excepción. Esta versión quita las reglas por
> producto: el POS junta los números y el dueño los lee.

## En corto

- **Una bitácora, no reglas:** por día y por hora, lo que contaron las impresoras al lado de lo que se cobró. El POS no descuenta nada por
  su cuenta ni marca productos con casillas.
- **La lee el dueño:** en Reportes › Impresiones por período (y su Excel). Nada nuevo en la pantalla de venta ni en F2.
- **Cobrar es lo de hoy:** «5» y Alt+1 son 5 copias; IMP sigue como está (#242).
- **Se quitan las tarjetas «Copias del panel» y «Celular o sin registrar»:** en hora pico no sirven, y sus números pasan a la bitácora.
- **Los escalones de copias** son el mayoreo del producto, como en eleventa (con una pregunta abajo sobre el «parejo»).

## La bitácora

Una tabla por día, con una fila por hora (y el total del día), para toda la tienda (la suma de las impresoras):

| Columna | De dónde sale |
|---|---|
| Copias contadas (B/N, color) | La tabla por función de la WF-6590, la que ya separa las copias de lo impreso (#243) |
| Copias cobradas | La cantidad de las líneas de copias de las ventas (el rápido Copia B/N, Copia color, las registradas en F2) |
| Impreso contado | El total de la impresora menos las copias |
| Impreso desde las PC | Lo que mandaron los agentes de las PC |
| Impreso sin PC | Impreso contado menos lo de las PC |
| Servicios vendidos | Cuántos de cada servicio (ACTA, CURP, RECIBO…), como ya salen en las ventas |
| IMP cobrado | El monto de la línea «Impresiones» (lo que no vino de F2: lo que se escribió a mano) |

- **Sin cuentas automáticas:** la bitácora no decide qué acta se imprimió ni qué parte de «IMP $10» fueron copias. Pone los números juntos;
  el dueño lo lee («a las 11, 40 copias contadas, 10 cobradas como copias y $60 de IMP a mano»).
- **Qué tanto se usa COP:** sale solo de dos columnas (copias cobradas entre copias contadas). Mientras los cajeros sigan con «IMP $10»
  saldrá bajo; cuando suba, la bitácora ya cuadra casi sola.
- **Por cajero,** en el Excel: las copias cobradas y el IMP a mano de cada uno.
- **Nunca inventa:** las mismas reglas de hoy para el contador (otra serie, contador que baja, saltos imposibles); esa hora dice que no
  se pudo contar.

## Cobrar

- **No cambia:** «5» y Alt+1, o Alt+1 cinco veces. IMP sigue para las impresiones y los servicios, como se decidió en el #242.
- **Copia color:** si el dueño quiere un rápido, es un producto más con su precio; no lleva nada especial.
- **Las actas:** se venden como hoy. Las que no se imprimen no cambian nada: la bitácora solo las cuenta.

## Los escalones de copias

- **El mayoreo del producto Copia B/N,** como cualquier producto y como en eleventa: $2; $1.50 desde 21; y el de más de 100.
- **Pregunta al dueño (el «parejo»):** con el mayoreo de siempre, 20 copias cuestan $40 y 21 copias $31.50. El dueño había elegido
  «parejo» (que se quede en $40 hasta que 1.50 × copias lo alcance, a las 27), pero eso es una regla propia para un producto. Opciones:
  1. **El mayoreo de siempre** (sin regla nueva): 21 copias $31.50, como se cobra a ojo hoy.
  2. **«Parejo» para todo el mayoreo de la tienda:** una sola regla, igual para todos los productos. Cambia el precio de otros productos
     con mayoreo, y deja de dar lo mismo que eleventa en esos casos.
  3. **«Parejo» solo en las copias:** lo que se había propuesto; es justo la clase de regla particular que se quiere evitar.

  Se recomienda la 1: sin reglas nuevas, y el salto lo ve el cajero en el renglón.

## Quitar las tarjetas

- Dejan de salir en F2 las tarjetas «Copias del panel» y «Celular o sin registrar». Lo que contaban está en la bitácora.
- El botón «Copias del panel» de F2 (registrar copias a mano, con su papel) se queda: es una venta de copias más.
- Las que estén por cobrar al actualizar se quedan hasta que se cobren o se marquen. No salen nuevas.
- Con esto, la pregunta del #283 (el mínimo de páginas en las tarjetas) deja de importar.

## Cómo encaja con «servicios, medir» (#242)

- **No cambia nada del #242:** los servicios se siguen cobrando como «Impresiones»; marcar un servicio sigue siendo solo para medir.
- **La bitácora suma datos para el mismo análisis de unos meses:** cuántas copias salieron y cuántas se cobraron como copias, lo impreso
  sin PC y los servicios vendidos, hora por hora.

## Lo que falta saber

1. El escalón de más de 100 copias (su precio).
2. Los escalones: la opción 1, 2 o 3 de arriba.
3. Si Copia color lleva su rápido.

## Qué se construye, en orden

1. La bitácora en Reportes › Impresiones por período y su Excel.
2. Quitar las tarjetas nuevas.
3. Los precios de mayoreo de las copias, según la respuesta.

Cada paso con sus pruebas, y su sección en docs/pruebas-en-tienda.md.
