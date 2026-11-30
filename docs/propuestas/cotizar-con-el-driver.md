# Cotizar con el cuadro del driver de Epson

> **Hecho el 2026-11-29** (el dueño: «haz la herramienta diagnosticar-driver y continúa con configurar desde el cuadro del driver»):
> - en Cotizar, el botón «Opciones del driver…» en la caja de Windows;
> - el papel de la lista de la Configuración, como en F2;
> - la herramienta `diagnosticar-driver`.
>
> **El póster ya se lee (2026-11-30):** se midió en la tienda con la herramienta. Se cotiza y se cobra al imprimir, cada página en sus hojas.
> [El póster, medido](#el-póster-medido-2026-11-30) · [Lo que ya está](#lo-que-ya-está-2026-11-29).
>
> **Estudio del 2026-11-29, para revisar con el dueño.** Él pidió estudiar si «Cotizar» puede usar el cuadro de configuración del propio
> driver de Epson (las «Preferencias de impresión»). Ahí hay funciones que también habría que cotizar, como una impresión en 9 hojas o en
> 4, y quien ya imprime lo conoce: no tiene que aprender otra herramienta. Es una propuesta, sin código.

## En corto

- **Sí se puede, en la caja de Windows.** Windows deja que un programa abra el cuadro del driver sin imprimir nada:
  [`DocumentProperties`](https://learn.microsoft.com/windows/win32/printdocs/documentproperties) con `DM_IN_PROMPT`. Es el mismo cuadro
  que sale en Word con «Propiedades de la impresora». Al dar Aceptar, regresa los ajustes elegidos (el DEVMODE). El agente de impresión
  **ya sabe leer** esos ajustes: es lo mismo que lee de cada trabajo real (`PrintTicketReader`). En la caja del navegador no: ahí no hay
  driver.
- **Lo común sale solo:** tamaño, tipo de papel, calidad, color o escala de grises, doble cara, copias y varias páginas por hoja (2 o 4
  por hoja). Vienen en la parte pública de Windows y el POS ya los usa al cobrar lo impreso.
- **El póster (una hoja en 2, 4, 9 o 16 hojas) va casi seguro en la parte privada de Epson**, que hoy no se lee. Por eso tampoco se
  detecta al imprimir: el «mosaico no se detecta» de [impresión](../impresion.md#lo-que-falta-o-no-funciona). Para leerlo hay que ver en
  la tienda qué cambia en esa parte al elegir cada póster. Es una medición corta, sin imprimir (abajo).
- **Lo mismo arregla dos cosas:** cotizar con el póster y **cobrar bien lo impreso en póster**, porque el agente lee el mismo DEVMODE en
  cada trabajo.
- **Dato de Control Print:** en sus 3,438 trabajos, todos dicen «1 página por hoja». O casi nadie usa varias por hoja, o el driver de
  Epson no lo dice donde se lee hoy (lo de la parte privada). La medición lo aclara.

## Cómo funcionaría

1. En Cotizar, junto a las opciones de siempre, un botón **«Opciones del driver…»**, con atajo, por ejemplo Alt+P.
2. Abre las **Preferencias de impresión de Epson** de la impresora elegida, ya con lo que se cotiza en ese momento (lo habitual de esa
   impresora). Es el cuadro de siempre: sus pestañas, «Varias páginas», «Póster», calidad, papel… Se maneja con el teclado como en Windows
   (Tab, Alt+letra, Enter acepta, Esc cancela).
3. **Aceptar:** la caja lee lo elegido y vuelve a calcular el precio al instante, como hoy con cada opción. Se ve qué cambió: «Póster 3×3
   · 9 hojas», «4 páginas por hoja», «Doble cara». **Cancelar:** nada cambia.
4. Las opciones que no entiende el POS (un ajuste de color, una marca de agua) se quedan en lo que se guarda de la cotización, aunque no
   cambien el precio.
5. **Después, si se quiere: «Imprimir lo cotizado»** con esos mismos ajustes. Así lo impreso sale exacto a lo cotizado y se liga solo.
   Es un paso aparte (imprimir el PDF desde la caja); por ahora se imprime desde el programa de siempre, como hoy.

## Cómo se calcula cada cosa

| En el cuadro del driver | Cómo cambia el precio | Dónde viene | Hoy |
|---|---|---|---|
| Tamaño, papel, calidad, color, doble cara, copias | Como ya se calcula al imprimir | Parte pública (PrintTicket) | Ya se lee al imprimir |
| 2 o 4 páginas por hoja | Menos hojas; cada página, en una parte de la hoja (la tinta, entre las páginas por hoja) | Pública, **si el driver de Epson lo dice ahí** (por confirmar) | El cálculo ya lo sabe hacer |
| Póster 2×1, 2×2, 3×3, 4×4 | Cada página sale en 2, 4, 9 o 16 hojas, y se agranda: la tinta se multiplica casi por las mismas hojas (menos las orillas que se encimen) | Privada de Epson (por medir) | No se detecta ni al imprimir |
| Marca de agua, ajustes de color | Casi nada; se guarda, no se cobra aparte | Privada | No se lee |

## Lo que hay que medir en la tienda (un sábado o domingo, unos 15 minutos, sin imprimir nada)

Una herramienta nueva en `PapeleriaPos.Herramientas.exe`, `diagnosticar-driver --cola "<nombre de la cola>"`. Abre las Preferencias de
impresión de esa cola una y otra vez. Cada vez que se da Aceptar, guarda lo que regresa el driver: el DEVMODE completo, con su parte
privada, y el PrintTicket que da Windows. Al final dice **qué bytes y qué renglones cambiaron** de una vez a la otra. No imprime ni
cambia la configuración guardada de la impresora (`DocumentProperties` sin guardar en la cola).

Las opciones, de una en una, cada una contra «normal»:

| # | Qué se elige en el cuadro |
|---|---|
| 1 | Nada (como está): la referencia |
| 2 | 2 páginas por hoja |
| 3 | 4 páginas por hoja |
| 4 | Póster 2×2 |
| 5 | Póster 3×3 |
| 6 | Póster 2×1 y 4×4, si los trae |
| 7 | Doble cara |
| 8 | Cartulina (o fotográfico) en el tipo de papel |
| 9 | Calidad alta |

En la primera WF-6590 (la que leía Control Print). También en la otra WF-6590 si tiene el mismo driver, y en la L5590, que puede traer
otro.

## Lo que falta decidir (con lo que recomiendo)

1. **¿Se hace?** Recomiendo sí, en dos partes:
   - **primero la medición del driver**, que también sirve para cobrar bien lo impreso en póster;
   - **luego el botón en Cotizar**.
2. **El atajo:** Alt+P en Cotizar (por revisar que no lo use otra cosa ahí).
3. **«Imprimir lo cotizado» desde la caja:** recomiendo dejarlo para después. Cotizar con el cuadro del driver ya da el precio correcto,
   y la tienda sigue imprimiendo como siempre.
4. **La caja del navegador:** se queda sin el botón (no tiene driver), con las opciones de siempre.

## Lo que no se sabe todavía

- Si el driver de Epson en la caja 2 (Windows 10, pocos recursos) abre el cuadro rápido. Suele tardar un par de segundos la primera vez.
- Si «varias páginas por hoja» del driver de Epson va en la parte pública o en la privada. En los datos de Control Print nunca apareció.
- Cuánto se enciman las orillas en el póster (si «Márgenes de corte» o «Líneas de corte» agregan hojas o tinta). Lo dice una prueba
  impresa, más adelante.

## Lo que ya está (2026-11-29)

- **En Cotizar, «Opciones del driver…»** (solo en la caja de Windows, si esta PC tiene la cola de esa impresora en caja.json):
  - abre las Preferencias de impresión del driver con lo de la pantalla puesto (tamaño, color, doble cara y copias) y lo demás como se
    dejó la última vez;
  - al Aceptar se cotiza lo elegido: tamaño, papel, calidad, color, doble cara, copias y páginas por hoja, y la pantalla dice qué se
    tomó del driver;
  - lo que el POS no conoce (un papel o una calidad del driver que no están en la lista) se dice y se deja como estaba;
  - Cancelar no cambia nada.

  Lo elegido se lee como el agente lee cada impresión (`PrintTicketReader`). No imprime ni cambia lo guardado de la impresora.
- **El papel, de la lista de la Configuración:** en Cotizar, «Papel» es la misma lista que la de F2 («Carta · Cartulina»), con su
  tamaño y su tipo; el papel por omisión dice «(por omisión)». Uno que no está en la lista (lo habitual de la impresora, o lo del
  driver) sale como «no está en la lista».
- **`diagnosticar-driver --cola "<cola>"`**, en `PapeleriaPos.Herramientas.exe`:
  - guarda lo que tiene la cola y, por cada opción que se escriba, abre el cuadro del driver;
  - lo que regresa (DEVMODE y PrintTicket) va a una carpeta con resumen.md: qué campos públicos, qué bytes privados y qué renglones del
    PrintTicket cambiaron contra lo de la cola.
- **Lo que falta:**
  - ~~correr la medición en la tienda~~ (2026-11-30);
  - ~~con lo que salga, leer el póster: cotizarlo y cobrarlo al imprimir~~ (2026-11-30, abajo);
  - más adelante, «Imprimir lo cotizado».

## El póster, medido (2026-11-30)

El dueño corrió `diagnosticar-driver` en la WF-6590 (16 opciones) e imprimió un póster 2×2 en B/N. El dueño: «no solo en cotizar, si no
estoy mal imprimir tampoco lo registraba».

**Lo que se vio:**

- Ni el PrintTicket ni la parte pública del DEVMODE dicen póster. El PrintTicket lo da como «1 página por hoja», y el spool trae una página.
- Solo lo dice la parte privada de Epson (3,704 bytes; lleva su tamaño al principio y «EPSON WF-6590 Series» en 0x3C):

  | Byte (privado) | Qué es | Valores |
  |---|---|---|
  | 0x0509, parte baja | Diseño | 0 normal · 1 varias por hoja · 4 póster. La doble cara prende la parte alta (0x30) |
  | 0x0528–0x0529, con signo | Tamaño del póster | −1 2×2 (4 hojas) · −2 3×3 (9) · −3 4×4 (16) · −4 2×1 (2) |
  | 0x0524 | Páginas por hoja | 2 o 4 (esto sí lo dice el PrintTicket) |
  | 0x007C | Calidad | 1 borrador · 2 normal · 3 alta · 4 la más alta |

- Lo demás sale en lo público: doble cara (`dmDuplex`) y cartulina (`dmMediaType` 387).
- El póster 2×2 impreso movió **+4** un contador privado de Epson (`1.3.6.1.4.1.1248.1.2.2.23.1.1.4.1.3`). El contador de caras que lee
  el módulo no se había movido a los 31 segundos: la toma fue corta.

**Lo que se hizo:**

- `DevModeDelDriver.HojasDelPoster` lee esos dos bytes, y solo del driver de la WF-6590. Con otro modelo, sin medir, regresa 1 y se
  cobra como antes.
- **Al imprimir:** el agente lo manda (`HojasDelPoster` en los ajustes; una caja de antes no lo manda y vale 1). Cada página cuenta
  como tantas caras y hojas como su póster, cada una con la tinta medida de su página (la imagen crece a la hoja). Con póster no cuentan
  las páginas por hoja. F2 dice «Póster 2×2: cada página sale en 4 hojas.».
- **Al cotizar:** se toma del cuadro del driver, y «Póster» se puede elegir a mano (No, 2×1, 2×2, 3×3, 4×4). Póster y páginas por hoja
  se excluyen.
- **Lo cotizado contra lo impreso:** ahora se comparan las caras cotizadas. Antes se sacaban de las páginas por hoja, y un póster nunca
  salía «igual».
- **Sin medir todavía:** cuánto se enciman las orillas (márgenes o líneas de corte). Hoy cada hoja lleva la tinta completa de su página.
