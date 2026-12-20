using Microsoft.EntityFrameworkCore;
using System.Globalization;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Eleventa.Importacion;
using PapeleriaPos.Datos;
using PapeleriaPos.Herramientas;
using PapeleriaPos.Herramientas.Diagnostico;
using PapeleriaPos.Herramientas.Eleventa;
using PapeleriaPos.Herramientas.Ficticios;
using PapeleriaPos.Datos.Importacion;
using PapeleriaPos.Herramientas.Prueba;
using PapeleriaPos.Herramientas.Simulador;
using PapeleriaPos.Herramientas.Tienda;
using PapeleriaPos.Herramientas.Usuarios;
using PapeleriaPos.Impresion;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;

CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-MX");

return args switch
{
    ["generar-ficticios", .. var resto] => await GenerarFicticiosAsync(resto),
    ["diagnostico", .. var resto] => await DiagnosticoAsync(resto),
    ["importar-eleventa", .. var resto] => await ImportarEleventaAsync(resto),
    ["sincronizar-eleventa", .. var resto] => await SincronizarEleventaAsync(resto),
    ["observar-eleventa", .. var resto] => await ObservarEleventaAsync(resto),
    ["probar-envio-eleventa", .. var resto] => await ProbarEnvioEleventaAsync(resto),
    ["cerrar-turno-eleventa", .. var resto] => await CerrarTurnoEleventaAsync(resto),
    ["pin-usuario", .. var resto] => await PinUsuarioAsync(resto),
    ["preparar-caja", .. var resto] => await PrepararCajaAsync(resto),
    ["importar-control-print", .. var resto] => await ImportarControlPrintAsync(resto),
    ["importar-historial-control-print", .. var resto] => await ImportarHistorialControlPrintAsync(resto),
    ["recopilar-control-print", .. var resto] => await RecopilarControlPrintAsync(resto),
    ["diagnosticar-impresoras", .. var resto] => await DiagnosticarImpresorasAsync(resto),
    ["diagnosticar-driver", .. var resto] => DiagnosticarDriver(resto),
    ["analizar-control-print", .. var resto] => await AnalizarControlPrintAsync(resto),
    ["aplicar-depuracion", .. var resto] => await AplicarDepuracionAsync(resto),
    ["preparar-prueba", .. var resto] => await PrepararPruebaAsync(resto),
    ["probar-impresora-tickets", .. var resto] => await ProbarImpresoraTicketsAsync(resto),
    ["probar-lector", .. var resto] => await ProbarLectorAsync(resto),
    ["simular-cajas", .. var resto] => await SimularCajasAsync(resto),
    ["simular-central", .. var resto] => await SimularCentralAsync(resto),
    _ => Ayuda(),
};

static int Ayuda()
{
    Console.WriteLine("""
        Herramientas de Papelería POS

          generar-ficticios [--salida ficticios.db] [--semilla 2026] [--reemplazar]
              Crea una base con una papelería inventada: catálogo, un año de ventas y existencias.

          diagnostico [--base ficticios.db] [--salida diagnostico.xlsx] [--desde 2025-10-01]
              Analiza una base y deja el resultado en Excel, una hoja por análisis. Con --desde, solo las
              ventas a partir de ese día (las existencias siempre son las actuales).

          importar-eleventa (--fdb PDVDATA.FDB [--firebird32 <carpeta>] [--firebird64 <carpeta>]
                             | --servidor <PC> --ruta <C:\...\PDVDATA-ENSAYO.FDB> [--puerto 3050] --usuario <usuario>)
                            --duenio <usuario o número> [--salida eleventa.db] [--reemplazar]
              Importa una copia de la base de eleventa (catálogo, ventas, existencias y usuarios). La original no se abre.
              Con --fdb lee el archivo con el Firebird embebido: por omisión lo busca en firebird25-32\embed y firebird25,
              junto a la carpeta de la base. Con --servidor lee una copia en el Firebird de otra PC, por la red y en una sola
              transacción de solo lectura (en la tienda, la copia del ensayo en la caja principal, desde la caja 2); nunca la
              base en uso: una ruta que termina en PDVDATA.FDB no se acepta. La clave de Firebird se pide al correrlo (o va
              en la variable ELEVENTA_CLAVE).
              De cada usuario activo de eleventa trae solo su número y su nombre (nunca su clave): llega sin PIN y con los
              permisos por defecto. --duenio dice cuál es el dueño (su usuario o su número en eleventa): queda con todos los
              permisos y con el PIN de 4 cifras que se pide aquí, dos veces y sin que se vea (solo para pruebas o para
              automatizar, en la variable POS_PIN). Él les pone su PIN a los demás en Configuración › Usuarios y permisos.

          importar-eleventa (--fdb PDVDATA.FDB [--firebird32 <carpeta>] [--firebird64 <carpeta>] | --servidor … --ruta … --usuario …)
                            --base pos.db [--duenio <usuario o número>] [--simular]
              La importación final, al dejar eleventa: trae a la base de la tienda (la que se armó con importar-eleventa y
              donde corrió el piloto) el historial de ventas de eleventa, sin las ventas que mandó la caja 2 (ya están ahí
              como ventas, con sus devoluciones). Solo el historial: el catálogo ya está y las existencias salen del conteo.
              Los usuarios de eleventa que falten llegan sin PIN (los que ya estaban no cambian de PIN ni de permisos).
              Se puede correr más de una vez: lo que ya estaba no se duplica y lo que cambió en eleventa se actualiza.
              Antes deja una copia de la base junto a ella. Dice qué hizo, qué no trajo y por qué, y lo que hay que
              revisar a mano. Con --simular dice qué haría, sin guardar nada. --duenio solo hace falta si la base no tiene
              dueño (nadie con PIN y «Usuarios y permisos»).

          pin-usuario --base pos.db --usuario <nombre, usuario o número de eleventa>
              Le pone (o le cambia) el PIN a un usuario, al instalar o si se le olvidó, desde la PC del servicio: se pide dos
              veces y sin que se vea, con la misma regla que Configuración › Usuarios y permisos (4 cifras). Solo para
              pruebas o para automatizar, va en la variable POS_PIN. Queda en la bitácora, sin el PIN. Donde está instalado
              el servicio (la caja 2), lo mismo sin las herramientas: PapeleriaPos.Servicio.exe pin-usuario --usuario <…>,
              con la base de su configuración.

          observar-eleventa --servidor <PC> --ruta <C:\...\PDVDATA.FDB> [--puerto 3050] --usuario <usuario>
                            [--carpeta <carpeta>]
              Para entender qué escribe eleventa (el piloto, paso 2): toma una foto de toda su base, solo leyendo;
              después de hacer algo en eleventa (cobrar, cancelar, un corte) toma otra y dice qué renglones aparecieron
              o cambiaron y qué contadores avanzaron. Si fue una cancelación, una devolución o un cierre de turno, dice
              también si eleventa hizo lo mismo que escribe la caja 2; si fue un ajuste de inventario (Inventario ›
              Ajustes), si quedó como lo escribiría el POS y si eleventa tocó otra tabla. Cada comparación queda en un archivo de --carpeta
              (por omisión, AppData\Local\PapeleriaPos\observaciones-eleventa, que no se sincroniza con OneDrive):
              son datos reales, no van al repositorio. scripts\observar-en-vivo.cmd lo abre ya configurado.

          probar-envio-eleventa --ruta <copia.fdb> [--puerto 3050] --usuario <usuario> --caja <ID> --cajero <ID>
                                (--articulo <ID de eleventa>:<cantidad> [--comun <nombre>:<importe>] [--pago <pesos>]
                                 | --ajuste <ID de eleventa>:<diferencia> [--hora <aaaa-mm-ddThh:mm:ss>]
                                 | --recepcion <ID de eleventa>:<cantidad>:<costo> [--hora <aaaa-mm-ddThh:mm:ss>])
              Manda una venta de prueba a una copia de eleventa como la mandará la caja 2 del piloto (paso 3) y dice
              qué cambió en la base, como observar-eleventa. Solo contra un Firebird en esta misma PC, nunca contra la
              caja principal ni contra la base en uso (PDVDATA.FDB): la copia lleva otro nombre. --articulo y --comun se pueden repetir; el artículo va al precio de eleventa.
              Con --ajuste escribe un ajuste de inventario como el de Inventario › Ajustes de eleventa: la diferencia
              lleva su signo (12:-3 le quita 3 al producto 12; 12:0.5 le suma medio) y nunca es el total. Se puede
              repetir. --hora fija la hora del ajuste, que es su marca: repetir el mismo ajuste con la misma hora no
              lo escribe otra vez.
              Con --recepcion escribe una recepción de mercancía como el F4 de eleventa: un recibo por producto, su kardex,
              la existencia y el costo promedio (12:10:13.10 recibe 10 del producto 12 a $13.10). Se puede repetir: todos van
              en una sola recepción, toda o nada. --hora fija su marca: repetirla con la misma hora no la escribe otra vez.

          cerrar-turno-eleventa --servidor <PC> --ruta <C:\...\PDVDATA.FDB> [--puerto 3050] --usuario <usuario> --caja <ID>
              Para el turno propio de la caja nueva (Eleventa:TurnoPropio): cierra el turno que quedó abierto en una caja de
              eleventa que nadie usa, que es la que se le da a la caja nueva. Enseña el turno (cuándo se abrió, de quién,
              cuántas ventas tiene), pide escribir «CERRAR <ID>» y lo cierra como lo cierra eleventa, sin diferencia. Se
              niega si a esa caja entraron hoy en eleventa (puede estar abierto ahí). La clave de Firebird se pide al
              correrlo (o va en la variable ELEVENTA_CLAVE), nunca en la línea. Antes, un respaldo de eleventa.

          sincronizar-eleventa --base pos.db [--simular]
                               (--fdb PDVDATA.FDB [--firebird32 <carpeta>] [--firebird64 <carpeta>]
                                | --servidor <PC> --ruta <C:\...\PDVDATA.FDB> [--puerto 3050] --usuario <usuario>)
              Pone al día una base ya importada con lo que dice eleventa ahora (altas, precios, promociones,
              existencias), como lo hará la caja 2 del piloto cada pocos minutos. Con --fdb lee una copia; con
              --servidor, el Firebird de la caja principal por la red, solo leyendo. La clave se pide al correrlo
              (o va en la variable ELEVENTA_CLAVE). Con --simular dice qué cambiaría, sin guardar nada.

          importar-control-print --base pos.db [--control-print controlprint.db]
              Copia la configuración de costos de Control Print (tinta, papel, márgenes, calibración) a todas las
              sucursales, y la IP de su impresora si hay una sola sucursal. Sus trabajos no se importan. Por
              omisión lee la base de Control Print de esta PC.

          importar-historial-control-print --base pos.db [--carpeta <recopilación>] [--sucursal <clave>]
              Trae a la base del POS los trabajos de una recopilación de Control Print (la más nueva, si no se dice cuál), solo
              para consultar: el concentrado de lo que imprimió la tienda, con los servicios que se reconocen por el nombre (la
              CURP, el recibo de CFE…), en el Excel de Reportes › Impresiones por período. Nunca salen en F2 ni se cobran, y
              Control Print no se toca. Se puede correr otra vez con una recopilación más nueva: lo que ya estaba se pone al día.
              Con el servicio del POS detenido (escribe en su base).

          recopilar-control-print --servidor <IP o nombre> [--puerto 47815] [--salida <carpeta>] [--desde AAAA-MM-DD]
                                  [--miniaturas] [--huella <SHA-256 del certificado>]
              Junta los datos de Control Print para seguir con el módulo de impresión, SOLO LEYENDO por su red (no cobra, no
              cambia ni borra nada): los trabajos con todos sus campos, las copias, el resumen y las caras de cada día, las
              cotizaciones, las lecturas de la impresora, la configuración (costos y ajustes) y los usuarios (solo sus
              nombres); con --miniaturas, también la de cada trabajo en PNG. Pide el código de conexión (Control Print →
              Ajustes → Red, en la PC servidora) sin que se vea: escríbelo cuando salga «Código de conexión:» (lo que se
              teclee antes queda a la vista). Nunca lo escribe en pantalla ni en archivos. La variable
              CONTROLPRINT_CODIGO es solo para las pruebas y la automatización: escrita en la terminal, el código se queda en
              su historial. Con --huella (la de docs/impresion.md), lo que conteste antes del código ya es el Control Print de
              verdad. Deja una carpeta con la fecha en --salida (por omisión ~/.cache/control-print-datos, o
              Documentos\TPV\control-print-datos en Windows) con control-print.db y un README.md. Ctrl+C lo detiene: al
              volver a correrlo ese día, sigue donde se quedó.

          analizar-control-print [--carpeta <recopilación>] [--base pos.db [--sucursal <clave>]] [--eleventa <ventas.csv>] [--salida <archivo.md>]
              Lee lo que juntó recopilar-control-print (control-print.db, SOLO LEYENDO) y deja un informe corto para leerlo con el
              dueño: los trabajos por mes, PC y cola; las copias del panel; las cotizaciones guardadas, usadas y cobradas; los precios
              puestos a mano o especiales; las no vendidas por motivo; las hojas que faltaron; lo medido contra lo estimado, y el precio
              de Control Print contra el que da el cálculo del módulo para los mismos trabajos (con los costos de Control Print y, con
              --base, también con los de esa base del POS). También por qué no coincide el precio (la calibración de cada día), la
              tinta que bajó de verdad, lo que contó la impresora sin registrarse, cuándo se imprime y, con --eleventa (lo que deja
              scripts/ventas-impresiones-eleventa.sql), lo cobrado en eleventa. Sin documentos, notas ni nombres de clientes. Por omisión toma la
              recopilación más nueva de ~/.cache/control-print-datos (Documentos\TPV\control-print-datos en Windows) y deja el
              informe junto a ella (analisis.md): son datos de la tienda, no van al repositorio.

          diagnosticar-driver --cola "<nombre de la cola>" [--salida <carpeta>]
              Solo en Windows. Dónde guarda el driver cada opción de sus Preferencias de impresión (el póster, las páginas por hoja):
              guarda lo que tiene la cola y luego, por cada opción que escribas, abre el cuadro del driver; la eliges ahí y das
              Aceptar. Guarda lo que regresa (el DEVMODE y su PrintTicket) y dice qué cambió contra lo de la cola. «salir» termina.
              No imprime ni cambia lo guardado de la impresora. Deja una carpeta <fecha>-driver en --salida (la de
              diagnosticar-impresoras) con resumen.md: son datos de la tienda, no van al repositorio.

          diagnosticar-impresoras --ip <IP> [--ip <IP>…] [--salida <carpeta>]
              Para el fin de semana en la tienda: lee por la red cada impresora de inyección (las dos WF-6590 y la L5590), SOLO
              LEYENDO: preguntas SNMP (GET, comunidad «public»: qué modelo dice ser, su serie, su contador, la descripción, la
              capacidad y el nivel de cada tinta, y el estado Epson «st») y su página de estado (la barra de la caja de
              mantenimiento). Dice cómo la leería el módulo y lo que hay que anotar (si da sus niveles, su contador, su serie, si
              tiene caja de mantenimiento). Deja impresoras.md en --salida (por omisión ~/.cache/impresoras-diagnostico, o
              Documentos\TPV\impresoras-diagnostico en Windows), en una carpeta con la fecha: son datos de la tienda (las series),
              no van al repositorio. No cambia nada en las impresoras ni manda nada a imprimir.

          diagnosticar-impresoras --ip <IP> [--ip <IP>…] --antes-y-despues [--vigilar-ipp] [--vigilar-estado] [--espera 5] [--salida <carpeta>]
              Antes y después: qué cambia en cada impresora al imprimir desde un celular, sacar una copia o escanear. Toma una foto
              de cada impresora; pide «Escribe qué vas a hacer (p. ej. "copia color panel") y Enter», toma la foto de antes, espera a
              que hagas eso y oprimas Enter otra vez, espera --espera segundos (por omisión 5, para que suban los contadores) y toma
              la de después. Así las veces que quieras; «salir» o Ctrl+C termina. Cada foto, SOLO LEYENDO y con su hora: las
              caminatas SNMP (v2c o v1, «public») de Printer-MIB (1.3.6.1.2.1.43), Host Resources (1.3.6.1.2.1.25.3), el árbol de
              Epson (1.3.6.1.4.1.1248, sin su intérprete de comandos) y el del PWG (1.3.6.1.4.1.2699), y el sistema; el «st» de
              Epson (color y B/N); IPP Get-Printer-Attributes y Get-Jobs (ipps://<IP>:631/ipp/print, o ipp://); eSCL
              (ScannerCapabilities y ScannerStatus; un 404 también se anota) y las páginas de Web Config sin contraseña, con sus
              números. Con --vigilar-ipp pregunta Get-Jobs cada segundo mientras haces la acción y anota cada trabajo que ve; con
              --vigilar-estado lee cada segundo el contador, el estado y el panel de la impresora, su «st» y su escáner (eSCL), y
              anota con su hora lo que cambia (para ver cuándo empieza y termina cada copia). Deja
              una carpeta <fecha>-antes-y-despues en --salida (la misma de arriba) con las fotos tal cual, lo que cambió y
              resumen.md, que se reescribe tras cada acción. Los nombres de documentos y de quien imprime (IPP) se guardan
              enmascarados (3 letras, la extensión y cuántas letras tenía). No cambia nada en las impresoras ni manda nada a imprimir.

          aplicar-depuracion --desde pos-anterior.db --base eleventa-nueva.db
              Repite en una importación nueva de eleventa lo que se decidió al depurar el catálogo en otra base (dar
              de baja, juntar, cambiar la unidad), buscando cada producto por su ID de eleventa.

          preparar-caja --base ficticios.db
              Da de alta la Caja 1 y usuarios de prueba (ver README) en una base de prueba.

          preparar-prueba [--salida prueba.db] [--ejemplos Ejemplos] [--reemplazar]
              La base de la prueba con una persona real: la papelería ficticia con la caja y los usuarios de prueba,
              un chat de Telegram simulado, impresiones por cobrar, y una factura XML y una nota PDF de ejemplo.

          probar-impresora-tickets --impresora <IP>[:puerto]
              Para el fin de semana en la tienda: qué hace la impresora de tickets que comparten las dos cajas cuando le
              llegan dos tickets a la vez. Manda dos tickets de prueba como los manda la caja (al puerto 9100), cada uno
              por su conexión: primero a la vez y después casi juntos. Dice cuándo terminó cada uno o qué error dio; en el
              papel se ve si salieron completos. No toca eleventa ni ninguna base. scripts\probar-impresora-tickets.cmd
              lo abre.

          probar-lector
              Para el fin de semana en la tienda: qué manda el lector y a qué ritmo. Con cada código escaneado dice qué
              llegó y el tiempo entre tecla y tecla, y si en el cobro la caja lo reconoce como el lector (caja.js,
              RAFAGA_MS). scripts\probar-lector.cmd lo abre.

          probar-lector --puertos
          probar-lector --puerto COM3 [--baudios 9600] [--paridad None] [--bits 8] [--parada 1] [--fin Auto]
                        [--silencio 100] [--flujo Ninguno] [--dtr true] [--rts true]
              El lector configurado como puerto COM (como lo tiene eleventa en la caja 2): dice los puertos COM de la
              PC y, con --puerto, lo abre como lo abre la caja y enseña lo que llega: los bytes de cada pedazo con su
              tiempo, y cada código con lo que tardó y con qué terminó (CR, LF, CRLF o una pausa). Si otro programa
              tiene el puerto (eleventa abierto), dice OCUPADO y lo vuelve a intentar cada 3 s; si no existe, lo
              vuelve a buscar. Al final dice cómo queda «Lector» en caja.json. No toca eleventa ni ninguna base.
              scripts\probar-lector.cmd --puerto COM3 lo abre.

          simular-cajas (--servicio <url> | --iniciar-servicio <PapeleriaPos.Servicio.exe o .dll> [--base prueba.db])
                        [--cajas 2] [--tickets 120] [--minutos 10] [--caida 30s@50%] [--caida-caja <n>] [--salida informe.md]
                        [--semilla 2026] [--donde "PC de desarrollo"] [--pid <proceso del servicio>] [--nucleos <n>] [--catalogo-por <n>]
                        [--dueno usuario:PIN] [--cajero usuario:PIN] [--encargado usuario:PIN] [--bandeja-central]
              El día pico con varias cajas (docs/prueba-sucursales-linux.md): da de alta las cajas con el PIN del dueño (o usa
              las que ya había: «Caja simulada 1», «2»…) y cada una vende sus --tickets como la caja de verdad, sin la pantalla:
              con su copia del catálogo, su contingencia y su base local en una carpeta temporal, en --minutos (0: sin esperas).
              Con --caida, la red de una caja (la última, o --caida-caja) se cae a media jornada: «30s@50%», «2m@40%» o «5t@50%»
              (5 tickets de esa caja). Mide cada operación (la mitad, 19 de 20, 99 % y la peor) contra las metas, la memoria del
              servicio y la copia; hace el corte de cada turno y cuadra todo contra la caja principal. El informe sale en la
              consola y, con --salida, en un archivo.
              Con --iniciar-servicio arranca su propio servicio en esta PC, con una copia de --base (sin ella, arma la base de
              prueba como preparar-prueba), y lo detiene al terminar; con --nucleos, ese servicio usa solo esos núcleos (para
              parecerse a la caja principal en una PC con muchos), y con --catalogo-por 4 su catálogo es del tamaño del de la
              tienda (cada producto 4 veces). Con --servicio, solo uno de prueba (su api/estado lo dice):
              nunca el de la tienda ni uno en el piloto con eleventa. Los usuarios, por omisión, los de la base de prueba.
              Con --bandeja-central (y --iniciar-servicio), el servicio lleva encendida la bandeja de lo que sube al central, para
              medir lo que cuesta en el cobro y el escaneo; el informe dice al final cuánto quedó por subir.
              Sale con 0 si cuadra, 1 si no cuadra o algo falló, 2 si no pudo empezar. scripts\simular-dia-pico.cmd lo abre.

          simular-central --iniciar-servicio <PapeleriaPos.Servicio.exe o .dll> [--cajas 2] [--tickets 15] [--semilla 2026]
                          [--sin-diferencia-sembrada] [--salida informe-central.md]
              Paso 7 (docs/prueba-sucursales-linux.md): levanta el servidor central y dos sucursales simuladas, corta la red hacia el
              central y de una caja durante la venta del día, espera a que todo suba, verifica el cuadre de ambas sucursales y confirma
              que una diferencia sembrada en una réplica se detecte de forma explícita.
        """);
    return 1;
}

static async Task<int> ImportarEleventaAsync(string[] args)
{
    // De dónde: una copia de la base en esta PC (--fdb, con el Firebird embebido) o una copia en el Firebird de otra PC (--servidor,
    // por la red; revisión del PR #144: en la tienda, la copia del ensayo en la caja principal, leída desde la caja 2).
    var fdb = Opcion(args, "--fdb");
    var servidor = Opcion(args, "--servidor");
    if (fdb is null == servidor is null)
    {
        Console.Error.WriteLine("Indica de dónde leer eleventa: --fdb (una copia de la base en esta PC, por ejemplo PDVDATA.FDB) o --servidor, "
            + "--ruta y --usuario (una copia en el Firebird de otra PC).");
        return 1;
    }
    if (fdb is not null && !File.Exists(fdb))
    {
        Console.Error.WriteLine($"No existe {fdb}: indica con --fdb la copia de la base de eleventa.");
        return 1;
    }
    ServidorEleventa? enServidor = null;
    if (servidor is not null)
    {
        if (Opcion(args, "--ruta") is not { } rutaEleventa || Opcion(args, "--usuario") is not { } usuarioFirebird)
        {
            Console.Error.WriteLine("Con --servidor van --ruta (la copia de la base en esa PC, como la ve ella) y --usuario (el de su Firebird).");
            return 1;
        }
        // Nunca la base con la que vende eleventa: la importación lee todo el historial, y eso se lee de una copia (decidido, por revisar).
        if (LectorEleventa.EsLaBaseEnUso(rutaEleventa))
        {
            Console.Error.WriteLine($"{rutaEleventa} es la base con la que vende eleventa: la importación lee una copia con otro nombre (la del "
                + "ensayo, PDVDATA-ENSAYO.FDB, hecha con gbak; docs/pruebas-en-tienda.md), nunca la base en uso.");
            return 1;
        }
        if (!int.TryParse(Opcion(args, "--puerto") ?? "3050", CultureInfo.InvariantCulture, out var puerto))
        {
            Console.Error.WriteLine("--puerto es un número (el de Firebird es 3050).");
            return 1;
        }
        enServidor = new ServidorEleventa(servidor, rutaEleventa, usuarioFirebird, "", puerto);
    }
    var final = Opcion(args, "--base");
    if (final is not null && !File.Exists(final))
    {
        Console.Error.WriteLine($"No existe la base {final}. La importación final va a la base de la tienda (la que se armó con importar-eleventa).");
        return 1;
    }
    var salida = Opcion(args, "--salida") ?? "eleventa.db";
    var reemplazar = args.Contains("--reemplazar");
    if (final is null && File.Exists(salida) && !reemplazar)
    {
        Console.Error.WriteLine($"Ya existe {salida}. Usa --reemplazar para sobrescribirla.");
        return 1;
    }
    // El dueño (el piloto alfa, 2026-10-25): sin él, en una base sin dueño nadie podría entrar a la caja. Se revisa antes de leer
    // eleventa, que tarda.
    var duenio = Opcion(args, "--duenio");
    if (duenio is null && (final is null || !await TieneDuenioAsync(final)))
    {
        Console.Error.WriteLine(final is null ? UsuariosDeLaTienda.FaltaElDuenio
            : $"La base {final} no tiene dueño (nadie con PIN y «Usuarios y permisos»). {UsuariosDeLaTienda.FaltaElDuenio}");
        return 1;
    }

    DatosEleventa eleventa;
    if (enServidor is not null)
    {
        // La clave no va en la línea de comandos (se queda en el historial y en la lista de procesos): la variable ELEVENTA_CLAVE,
        // o se pide aquí sin mostrarla.
        if ((Environment.GetEnvironmentVariable("ELEVENTA_CLAVE") is { Length: > 0 } variable ? variable : PedirClave()) is not { } clave)
        {
            Console.Error.WriteLine("Falta la clave del Firebird de eleventa (escríbela, o ponla en la variable ELEVENTA_CLAVE).");
            return 1;
        }
        enServidor = enServidor with { Clave = clave };
        Console.WriteLine($"Leyendo {enServidor} (solo lectura, en una sola foto)…");
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            eleventa = await LectorEleventa.LeerAsync(enServidor);
        }
        catch (System.Data.Common.DbException ex)
        {
            Console.Error.WriteLine(LectorEleventa.ExplicarEnConsola(ex, enServidor));
            return 1;
        }
        Console.WriteLine($"Leído en {reloj.Elapsed.TotalSeconds:N1} s.");
    }
    else
    {
        var carpeta = Path.GetDirectoryName(Path.GetFullPath(fdb!))!;
        var firebird = new FirebirdLocal(
            Opcion(args, "--firebird32") ?? Path.Combine(carpeta, "firebird25-32", "embed"),
            Opcion(args, "--firebird64") ?? Path.Combine(carpeta, "firebird25"));
        eleventa = await LectorEleventa.LeerAsync(fdb!, firebird, Console.WriteLine);
    }
    var usuarios = eleventa.Usuarios ?? [];
    FilaUsuario? delDuenio = null;
    if (duenio is not null)
    {
        (delDuenio, var noEs) = UsuariosDeLaTienda.Elegir(usuarios, duenio);
        if (delDuenio is null)
        {
            Console.Error.WriteLine(noEs);
            Console.Error.WriteLine("Los usuarios activos de eleventa (número, usuario y nombre):");
            foreach (var linea in UsuariosDeLaTienda.Lista(usuarios))
                Console.Error.WriteLine(linea);
            return 1;
        }
    }
    if (final is not null)
        return await ImportacionFinalAsync(final, eleventa, args.Contains("--simular"), delDuenio);

    // El PIN del dueño, antes de escribir nada: si no se pudo, no queda una base a medias.
    var nombreDuenio = UsuariosDeEleventa.NombreEnElPos(delDuenio!);
    Console.WriteLine($"El dueño será {nombreDuenio} (número {delDuenio!.Id} en eleventa), con todos los permisos. Escribe su PIN de "
        + $"{PapeleriaPos.Nucleo.Usuarios.PinDeQuienAdministra.Cifras} cifras: con él entra a la caja y da de alta las PC.");
    if (PinDelDuenio(nombreDuenio) is not { } pin)
        return 1;
    if (!PrepararSalida(salida, reemplazar))
        return 1;

    Console.WriteLine("Pasando al modelo del POS…");
    var datos = ImportadorEleventa.Importar(eleventa);

    await using (var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={salida}")))
    {
        await BaseDeLasHerramientas.PrepararAsync(db);
        await GuardadoLote.GuardarAsync(datos, db);
    }
    // Los usuarios: los de eleventa sin PIN y el dueño con todos los permisos y su PIN (en otro contexto: el del lote no sigue cambios).
    ResultadoUsuarios deEleventa;
    PapeleriaPos.Nucleo.Usuarios.Usuario? dueno;
    await using (var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={salida}")))
        (deEleventa, dueno) = await UsuariosDeLaTienda.ImportarAsync(db, datos.Matriz.Id, usuarios, delDuenio, pin);

    var lineas = datos.Ventas.Sum(v => v.Lineas.Count);
    // Una base sin ninguna venta (una tienda recién abierta con su eleventa en cero): no hay primera ni última.
    var periodo = datos.Ventas.Count == 0
        ? "ninguna todavía"
        : $"{datos.Ventas.Min(v => HoraMexico.ALocal(v.FechaUtc)):d} a {datos.Ventas.Max(v => HoraMexico.ALocal(v.FechaUtc)):d}";
    Console.WriteLine($"""

        Base creada: {Path.GetFullPath(salida)}

        Catálogo
          Departamentos   {datos.Departamentos.Count,8:N0}
          Productos       {datos.Productos.Count,8:N0}  ({datos.Productos.Count(p => p.Activo):N0} activos)
          Códigos         {datos.Codigos.Count,8:N0}
          Precios         {datos.Precios.Count,8:N0}

        Ventas ({periodo})
          Tickets         {datos.Ventas.Count,8:N0}  ({datos.Ventas.Count(v => v.Cancelada):N0} cancelados)
          Líneas          {lineas,8:N0}
          Total           {datos.VentasCentavos / 100m,14:C0}

        Inventario
          Con existencia  {datos.Movimientos.Count,8:N0}
          Valor a costo   {datos.ValorInventarioCentavos / 100m,14:C0}
          Con mínimo      {datos.Variantes.Count(v => v.InventarioMinimo is not null || v.InventarioMaximo is not null),8:N0}  (o máximo: «Bajos en inventario»)

        Usuarios de eleventa (solo su número y su nombre, nunca su clave)
          Llegaron        {deEleventa.Nuevos,8:N0}  (sin PIN: el dueño se lo pone a cada uno en Configuración › Usuarios y permisos)
          Dueño           {dueno!.Nombre}: todos los permisos y su PIN. Donde se escribe el usuario (dar de alta una PC como caja), el suyo es «{dueno.NombreUsuario}».
          Su número       {dueno.EleventaId?.ToString(CultureInfo.InvariantCulture) ?? "—"} en eleventa (en la caja 2 del piloto, el de «Cajero» en servicio.json).
        """);
    if (datos.Avisos.Count > 0)
    {
        Console.WriteLine("\nPara revisar");
        foreach (var (aviso, veces) in datos.Avisos)
            Console.WriteLine($"  {veces,6:N0}  {aviso}");
    }
    return 0;
}

/// <summary>
/// Si la base ya tiene dueño (alguien activo, con PIN y con «Usuarios y permisos»), sin prepararla: la importación final deja antes
/// una copia de la base como estaba.
/// </summary>
static async Task<bool> TieneDuenioAsync(string ruta)
{
    await using var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={ruta}"));
    return await UsuariosDeLaTienda.TieneDuenioAsync(db);
}

/// <summary>El PIN del dueño, dos veces y sin que se vea (o de la variable POS_PIN, solo para pruebas o para automatizar).</summary>
static string? PinDelDuenio(string nombre) => PinUsuario.PedirPin(nombre, PinUsuario.Leer, Console.Error, PinUsuario.Intentos, administra: true);

/// <summary>
/// pin-usuario: le pone (o le cambia) el PIN a un usuario, al instalar o si se le olvidó (el piloto alfa, 2026-10-25), desde la PC
/// del servicio. Con la regla de «Usuarios y permisos» y en la bitácora, sin el PIN.
/// </summary>
static async Task<int> PinUsuarioAsync(string[] args)
{
    if (Opcion(args, "--base") is not { } ruta || !File.Exists(ruta))
    {
        Console.Error.WriteLine("Indica con --base la base de la tienda (pos.db).");
        return 1;
    }
    if (Opcion(args, "--usuario") is not { } buscado || buscado.Trim().Length == 0)
    {
        Console.Error.WriteLine("Indica con --usuario a quién: su nombre, su usuario o su número de eleventa.");
        return 1;
    }
    await using var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={ruta}"));
    await BaseDeLasHerramientas.PrepararAsync(db);
    return await PinUsuario.PonerAsync(db, buscado, PinUsuario.Leer, PinUsuario.Intentos, Console.Out, Console.Error);
}

/// <summary>
/// La importación final en la base de la tienda (docs/migracion-eleventa.md, «La importación final»): todo en una transacción,
/// después de dejar una copia de la base junto a ella; con --simular se deshace al final. También los usuarios de eleventa que
/// falten (sin PIN) y, si la base no tenía dueño, el de <paramref name="duenio"/>, con su PIN (se pide antes de la transacción:
/// mientras se escribe, la base queda apartada).
/// </summary>
static async Task<int> ImportacionFinalAsync(string ruta, DatosEleventa eleventa, bool simular, FilaUsuario? duenio)
{
    if (!simular)
        Console.WriteLine($"Copia de la base antes de importar: {CopiarAntesDeImportar(ruta)}");
    Console.WriteLine("Comparando con lo que ya tiene la base…");
    await using var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={ruta}"));
    await BaseDeLasHerramientas.PrepararAsync(db);
    var sucursalId = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db);
    string? pin = null;
    if (duenio is not null && await UsuariosDeLaTienda.TieneDuenioAsync(db))
    {
        // Con dueño, --duenio no cambia permisos: solo puede ser el mismo (los permisos se cambian en «Usuarios y permisos»).
        if (await UsuariosDeLaTienda.OtroDuenioAsync(db, sucursalId, duenio) is { } otro)
        {
            Console.Error.WriteLine(otro);
            return 1;
        }
        duenio = null;
    }
    else if (duenio is not null && !simular)
    {
        var nombre = UsuariosDeEleventa.NombreEnElPos(duenio);
        Console.WriteLine($"El dueño será {nombre} (número {duenio.Id} en eleventa), con todos los permisos. Escribe su PIN.");
        if ((pin = PinDelDuenio(nombre)) is null)
            return 1;
    }
    await using var transaccion = await db.Database.BeginTransactionAsync();
    ResultadoImportacionFinal resultado;
    ResultadoUsuarios deEleventa;
    PapeleriaPos.Nucleo.Usuarios.Usuario? nuevoDuenio = null;
    try
    {
        resultado = await ImportacionFinal.AplicarAsync(db, eleventa);
        (deEleventa, nuevoDuenio) = await UsuariosDeLaTienda.ImportarAsync(db, sucursalId, eleventa.Usuarios ?? [], duenio, pin);
    }
    catch (InvalidOperationException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
    if (simular)
        await transaccion.RollbackAsync();
    else
        await transaccion.CommitAsync();

    Console.WriteLine();
    Console.WriteLine($"{(simular ? "Simulación de la importación final" : "Importación final")} en {Path.GetFullPath(ruta)}");
    Console.WriteLine();
    foreach (var linea in ImportacionFinal.Describir(resultado))
        Console.WriteLine(linea);
    Console.WriteLine();
    Console.WriteLine($"Usuarios de eleventa (solo su número y su nombre): {deEleventa}. Los que llegan, sin PIN: el dueño se lo pone en "
        + "Configuración › Usuarios y permisos.");
    foreach (var aviso in deEleventa.Avisos.Distinct())
        Console.WriteLine($"  {aviso}");
    if (nuevoDuenio is not null)
        Console.WriteLine($"Dueño: {nuevoDuenio.Nombre}, con todos los permisos{(simular ? " (el PIN se pide al importar de verdad)" : " y su PIN")}. "
            + $"Donde se escribe el usuario, el suyo es «{nuevoDuenio.NombreUsuario}».");
    if (simular)
        Console.WriteLine("\nSimulación: no se guardó nada.");
    return 0;
}

/// <summary>
/// Antes de la importación final, una copia de la base junto a ella (con la copia en línea de SQLite, como los respaldos del
/// servicio): «pos.antes-de-importar-AAAA-MM-DD-HHmmss.db».
/// </summary>
static string CopiarAntesDeImportar(string ruta)
{
    var completa = Path.GetFullPath(ruta);
    var destino = Path.Combine(Path.GetDirectoryName(completa)!,
        $"{Path.GetFileNameWithoutExtension(completa)}.antes-de-importar-{DateTime.Now:yyyy-MM-dd-HHmmss}{Path.GetExtension(completa)}");
    static string Cadena(string archivo) => new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = archivo, Pooling = false }.ToString();
    using (var origen = new Microsoft.Data.Sqlite.SqliteConnection(Cadena(completa)))
    using (var copia = new Microsoft.Data.Sqlite.SqliteConnection(Cadena(destino)))
    {
        origen.Open();
        copia.Open();
        BaseDeDatos.Ajustar(origen);
        BaseDeDatos.Ajustar(copia);
        origen.BackupDatabase(copia);
    }
    return destino;
}

static async Task<int> SincronizarEleventaAsync(string[] args)
{
    if (Opcion(args, "--base") is not { } ruta || !File.Exists(ruta))
    {
        Console.Error.WriteLine("Indica con --base la base ya importada de eleventa (importar-eleventa).");
        return 1;
    }
    DatosEleventa eleventa;
    if (Opcion(args, "--fdb") is { } fdb)
    {
        var carpeta = Path.GetDirectoryName(Path.GetFullPath(fdb))!;
        eleventa = await LectorEleventa.LeerAsync(fdb, new FirebirdLocal(
            Opcion(args, "--firebird32") ?? Path.Combine(carpeta, "firebird25-32", "embed"),
            Opcion(args, "--firebird64") ?? Path.Combine(carpeta, "firebird25")), Console.WriteLine);
    }
    else if (Opcion(args, "--servidor") is { } servidor && Opcion(args, "--ruta") is { } rutaEleventa && Opcion(args, "--usuario") is { } usuario)
    {
        // La clave no va en la línea de comandos (se queda en el historial y en la lista de procesos): la variable
        // ELEVENTA_CLAVE, o se pide aquí sin mostrarla.
        if ((Environment.GetEnvironmentVariable("ELEVENTA_CLAVE") is { Length: > 0 } variable ? variable : PedirClave()) is not { } clave)
        {
            Console.Error.WriteLine("Falta la clave del Firebird de eleventa (escríbela, o ponla en la variable ELEVENTA_CLAVE).");
            return 1;
        }
        var conexion = new ServidorEleventa(servidor, rutaEleventa, usuario, clave, int.Parse(Opcion(args, "--puerto") ?? "3050", CultureInfo.InvariantCulture));
        Console.WriteLine($"Leyendo {conexion} (solo lectura)…");
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            eleventa = await LectorEleventa.LeerCatalogoAsync(conexion);
        }
        catch (System.Data.Common.DbException ex)
        {
            Console.Error.WriteLine(LectorEleventa.ExplicarEnConsola(ex, conexion));
            return 1;
        }
        Console.WriteLine($"Leído en {reloj.Elapsed.TotalSeconds:N1} s.");
    }
    else
    {
        Console.Error.WriteLine("Indica de dónde leer: --fdb (una copia) o --servidor, --ruta y --usuario (la caja principal).");
        return 1;
    }
    Console.WriteLine($"Eleventa: {eleventa.Productos.Count:N0} productos, {eleventa.Existencias.Count:N0} existencias, {eleventa.Promociones.Count:N0} promociones.");

    var simular = args.Contains("--simular");
    await using var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={ruta}"));
    await BaseDeLasHerramientas.PrepararAsync(db);
    await using var transaccion = await db.Database.BeginTransactionAsync();
    var resultado = await SincronizacionEleventa.AplicarAsync(db, eleventa, DateTime.UtcNow);
    if (simular)
        await transaccion.RollbackAsync();
    else
        await transaccion.CommitAsync();
    Console.WriteLine($"{(simular ? "Cambiaría" : "Cambió")}: {resultado}.");
    foreach (var (aviso, veces) in resultado.Avisos)
        Console.WriteLine($"  {veces,6:N0}  {aviso}");
    return 0;
}

static async Task<int> ObservarEleventaAsync(string[] args)
{
    if (Opcion(args, "--servidor") is not { } servidor || Opcion(args, "--ruta") is not { } ruta || Opcion(args, "--usuario") is not { } usuario)
    {
        Console.Error.WriteLine("Indica --servidor, --ruta y --usuario del Firebird de eleventa.");
        return 1;
    }
    if ((Environment.GetEnvironmentVariable("ELEVENTA_CLAVE") is { Length: > 0 } variable ? variable : PedirClave()) is not { } clave)
    {
        Console.Error.WriteLine("Falta la clave del Firebird de eleventa.");
        return 1;
    }
    var conexion = new ServidorEleventa(servidor, ruta, usuario, clave, int.Parse(Opcion(args, "--puerto") ?? "3050", CultureInfo.InvariantCulture));
    var carpeta = Opcion(args, "--carpeta")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PapeleriaPos", "observaciones-eleventa");
    Directory.CreateDirectory(carpeta);

    async Task<FotoEleventa?> FotoAsync()
    {
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var foto = await FotoEleventa.TomarAsync(conexion);
            Console.WriteLine($"Foto tomada ({foto.Tablas.Count} tablas, {reloj.Elapsed.TotalSeconds:N1} s).");
            return foto;
        }
        catch (System.Data.Common.DbException ex)
        {
            Console.Error.WriteLine(LectorEleventa.ExplicarEnConsola(ex, conexion));
            return null;
        }
    }

    Console.WriteLine($"Observando {conexion} (solo lectura). Las comparaciones van a {carpeta}.");
    if (await FotoAsync() is not { } anterior)
        return 1;
    for (var numero = 1; ; numero++)
    {
        Console.WriteLine();
        Console.WriteLine("Haz algo en eleventa, vuelve aquí y escribe qué hiciste (Enter: otra foto sin nota; «fin»: terminar).");
        Console.Write("> ");
        var nota = Console.ReadLine()?.Trim();
        if (nota is null || nota.Equals("fin", StringComparison.OrdinalIgnoreCase))
            return 0;
        if (await FotoAsync() is not { } actual)
            continue;
        var diferencia = ComparacionEleventa.Comparar(anterior, actual);
        // Si fue una cancelación, una devolución, un cierre de turno o un ajuste de inventario, ¿hizo eleventa lo mismo que escribe el POS?
        if (RevisionEnVivo.Revisar(anterior, actual) is { Count: > 0 } revision)
            diferencia += $"\nComparado con lo que escribe el POS (la caja 2) (✓ igual, ✗ distinto, · no se ve):\n{string.Join('\n', revision)}\n";
        Console.WriteLine(diferencia);
        var nombre = $"{HoraMexico.ALocal(actual.TomadaUtc):yyyy-MM-dd HH-mm-ss} {numero:00}{(nota.Length > 0 ? " " + string.Concat(nota.Where(c => !Path.GetInvalidFileNameChars().Contains(c))) : "")}.txt";
        await File.WriteAllTextAsync(Path.Combine(carpeta, nombre), $"{nota}\n{HoraMexico.ALocal(anterior.TomadaUtc):HH:mm:ss} → {HoraMexico.ALocal(actual.TomadaUtc):HH:mm:ss}\n\n{diferencia}");
        anterior = actual;
    }
}

static async Task<int> CerrarTurnoEleventaAsync(string[] args)
{
    if (Opcion(args, "--servidor") is not { } servidor || Opcion(args, "--ruta") is not { } ruta || Opcion(args, "--usuario") is not { } usuario
        || !int.TryParse(Opcion(args, "--caja"), NumberStyles.None, CultureInfo.InvariantCulture, out var caja))
    {
        Console.Error.WriteLine("Indica --servidor, --ruta y --usuario del Firebird de eleventa, y --caja (el ID de la caja en eleventa).");
        return 1;
    }
    if ((Environment.GetEnvironmentVariable("ELEVENTA_CLAVE") is { Length: > 0 } variable ? variable : PedirClave()) is not { } clave)
    {
        Console.Error.WriteLine("Falta la clave del Firebird de eleventa.");
        return 1;
    }
    var destino = new ServidorEleventa(servidor, ruta, usuario, clave, int.Parse(Opcion(args, "--puerto") ?? "3050", CultureInfo.InvariantCulture));
    try
    {
        await using var conexion = new FirebirdSql.Data.FirebirdClient.FbConnection(destino.Cadena());
        await conexion.OpenAsync();
        var visto = await TurnoViejoDeEleventa.VerAsync(conexion, caja);
        if (visto is { TurnoId: { } turno })
        {
            Console.WriteLine($"Caja {visto.CajaId} («{visto.Caja}») de eleventa en {destino}");
            Console.WriteLine($"  Última vez que entraron a ella en eleventa: {(visto.UltimoIngreso is { } ingreso ? ingreso.ToString("dd/MM/yyyy HH:mm") : "nunca")}");
            Console.WriteLine($"  Turno abierto: el {turno}, desde el {visto.Inicio:dd/MM/yyyy HH:mm}, de {visto.Cajero ?? "—"}");
            Console.WriteLine($"  Ventas en ese turno: {visto.Ventas} ({visto.Vendido:C})");
            if (visto.ArticulosSinCobrar > 0)
                Console.WriteLine($"  Tiene {visto.ArticulosSinCobrar} {(visto.ArticulosSinCobrar == 1 ? "artículo escaneado" : "artículos escaneados")} sin cobrar: se borran al cerrar.");
        }
        if (TurnoViejoDeEleventa.PorQueNo(visto, caja, DateTime.Now) is { } porque)
        {
            Console.Error.WriteLine(porque);
            return 1;
        }
        var confirmacion = TurnoViejoDeEleventa.Confirmacion(caja);
        Console.WriteLine();
        Console.WriteLine("Se va a cerrar ese turno en eleventa, como lo cierra su corte y sin diferencia. No se deshace.");
        Console.Write($"Para cerrarlo escribe {confirmacion} y Enter (cualquier otra cosa lo deja como está): ");
        if (Console.ReadLine()?.Trim() != confirmacion)
        {
            Console.WriteLine("No se cerró nada.");
            return 1;
        }
        var cierre = await TurnoViejoDeEleventa.CerrarAsync(conexion, visto!, DateTime.Now);
        Console.WriteLine(cierre.TurnoId is { } cerrado ? $"Listo: el turno {cerrado} de la caja {caja} quedó cerrado en eleventa." : "Ya no había turno abierto: no se cerró nada.");
        return 0;
    }
    catch (System.Data.Common.DbException ex)
    {
        Console.Error.WriteLine(LectorEleventa.ExplicarEnConsola(ex, destino));
        return 1;
    }
    catch (InvalidOperationException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
}

static async Task<int> ProbarEnvioEleventaAsync(string[] args)
{
    if (Opcion(args, "--ruta") is not { } ruta || Opcion(args, "--usuario") is not { } usuario
        || !int.TryParse(Opcion(args, "--caja"), out var cajaId) || !int.TryParse(Opcion(args, "--cajero"), out var cajeroId))
    {
        Console.Error.WriteLine("Indica --ruta de la copia, --usuario, --caja y --cajero (los ID de eleventa).");
        return 1;
    }
    // Escribe: mientras eleventa sea el oficial, solo en una copia servida en esta PC.
    if (Opcion(args, "--servidor") is { } otro && otro is not ("localhost" or "127.0.0.1" or "::1"))
    {
        Console.Error.WriteLine("Esta prueba escribe: solo va contra un Firebird en esta misma PC con una copia, nunca contra la caja principal.");
        return 1;
    }
    // Con eleventa en esta misma PC (una sola caja, o la caja principal), su base en uso también está en 127.0.0.1: lo de arriba ya no
    // la protege. Nunca la base con la que vende eleventa, antes de pedir la clave y de abrir ninguna conexión.
    if (LectorEleventa.EsLaBaseEnUso(ruta))
    {
        Console.Error.WriteLine($"{ruta} es la base con la que vende eleventa: esta prueba escribe, y solo va contra una copia con otro "
            + "nombre (la del ensayo, PDVDATA-ENSAYO.FDB, hecha con gbak; docs/pruebas-en-tienda.md), nunca contra la base en uso.");
        return 1;
    }
    if ((Environment.GetEnvironmentVariable("ELEVENTA_CLAVE") is { Length: > 0 } variable ? variable : PedirClave()) is not { } clave)
    {
        Console.Error.WriteLine("Falta la clave del Firebird de prueba.");
        return 1;
    }
    var servidor = new ServidorEleventa("127.0.0.1", ruta, usuario, clave, int.Parse(Opcion(args, "--puerto") ?? "3050", CultureInfo.InvariantCulture));

    var ajustes = new List<(int Producto, decimal Diferencia)>();
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (args[i] != "--ajuste")
            continue;
        if (args[i + 1].Split(':') is not [var producto, var diferencia] || !int.TryParse(producto, CultureInfo.InvariantCulture, out var productoId)
            || !decimal.TryParse(diferencia, NumberStyles.Number, CultureInfo.InvariantCulture, out var cuanto) || cuanto == 0)
        {
            Console.Error.WriteLine($"--ajuste {args[i + 1]}: se escribe <ID de eleventa>:<diferencia>, con su signo y sin ser cero (12:-3, 12:0.5).");
            return 1;
        }
        ajustes.Add((productoId, cuanto));
    }
    var recibidos = new List<RenglonParaRecibir>();
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (args[i] != "--recepcion")
            continue;
        if (args[i + 1].Split(':') is not [var producto, var cantidad, var costo] || !int.TryParse(producto, CultureInfo.InvariantCulture, out var productoId)
            || !decimal.TryParse(cantidad, NumberStyles.Number, CultureInfo.InvariantCulture, out var cuantos) || cuantos <= 0
            || !decimal.TryParse(costo, NumberStyles.Number, CultureInfo.InvariantCulture, out var aCuanto) || aCuanto < 0)
        {
            Console.Error.WriteLine($"--recepcion {args[i + 1]}: se escribe <ID de eleventa>:<cantidad>:<costo>, la cantidad positiva (12:10:13.10, 12:0.5:2.40).");
            return 1;
        }
        recibidos.Add(new RenglonParaRecibir(productoId, cuantos, aCuanto));
    }
    DateTime? horaDelAjuste = null;
    if (Opcion(args, "--hora") is { } hora)
    {
        if (!DateTime.TryParse(hora, CultureInfo.InvariantCulture, DateTimeStyles.None, out var fijada))
        {
            Console.Error.WriteLine($"--hora {hora}: se escribe aaaa-mm-ddThh:mm:ss.");
            return 1;
        }
        horaDelAjuste = fijada;
    }

    var articulos = new List<ArticuloParaEleventa>();
    await using (var c = new FirebirdSql.Data.FirebirdClient.FbConnection(servidor.Cadena()))
    {
        await c.OpenAsync();
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--articulo" && args[i + 1].Split(':') is [var id, var cantidad])
            {
                await using var precio = new FirebirdSql.Data.FirebirdClient.FbCommand("SELECT DESCRIPCION, PFINAL FROM PRODUCTOS WHERE ID = @id", c);
                precio.Parameters.AddWithValue("id", int.Parse(id, CultureInfo.InvariantCulture));
                await using var lector = await precio.ExecuteReaderAsync();
                if (!await lector.ReadAsync())
                {
                    Console.Error.WriteLine($"En la copia no hay producto con ID {id}.");
                    return 1;
                }
                var piezas = decimal.Parse(cantidad, CultureInfo.InvariantCulture);
                articulos.Add(new ArticuloParaEleventa(int.Parse(id, CultureInfo.InvariantCulture), lector.GetString(0).Trim(), piezas,
                    Math.Round((decimal)Convert.ToDouble(lector.GetValue(1)) * piezas, 2)));
            }
            else if (args[i] == "--comun" && args[i + 1].Split(':') is [var nombre, var importe])
                articulos.Add(new ArticuloParaEleventa(null, nombre, 1, decimal.Parse(importe, CultureInfo.InvariantCulture)));
        }
    }
    if (articulos.Count == 0 && ajustes.Count == 0 && recibidos.Count == 0)
    {
        Console.Error.WriteLine("Indica al menos un --articulo <ID>:<cantidad>, un --comun <nombre>:<importe>, un --ajuste <ID>:<diferencia> "
            + "o una --recepcion <ID>:<cantidad>:<costo>.");
        return 1;
    }
    if (recibidos.Count > 0)
    {
        if (articulos.Count > 0 || ajustes.Count > 0)
        {
            Console.Error.WriteLine("Una recepción sola, sin venta ni ajustes: así se ve qué cambió.");
            return 1;
        }
        return await PruebaDeRecepcion.CorrerAsync(servidor, new CajaEnEleventa(cajaId, cajeroId), recibidos, horaDelAjuste, Console.Out, Console.Error);
    }
    if (ajustes.Count > 0)
    {
        if (articulos.Count > 0)
        {
            Console.Error.WriteLine("Una venta o ajustes, no las dos cosas a la vez: así se ve qué cambió cada una.");
            return 1;
        }
        return await ProbarAjustesAsync(servidor, new CajaEnEleventa(cajaId, cajeroId), ajustes, horaDelAjuste);
    }

    var ahora = DateTime.Now;
    var total = articulos.Sum(a => a.Importe);
    var pago = Opcion(args, "--pago") is { } p ? decimal.Parse(p, CultureInfo.InvariantCulture) : Math.Ceiling(total);
    var venta = new VentaParaEleventa(ahora.AddMinutes(-1), ahora, pago, new TurnoParaEleventa(ahora.Date.AddHours(8), 0), articulos);

    var antes = await FotoEleventa.TomarAsync(servidor);
    var reloj = System.Diagnostics.Stopwatch.StartNew();
    var resultado = await EnvioEleventa.MandarAsync(servidor, new CajaEnEleventa(cajaId, cajeroId), venta);
    Console.WriteLine($"Mandada en {reloj.Elapsed.TotalMilliseconds:N0} ms: ticket {resultado.TicketId}, folio {resultado.Folio}, total {total:C}" +
        (resultado.FolioRepetido ? " (¡folio repetido!)" : "") + ".");
    Console.WriteLine();
    Console.WriteLine(ComparacionEleventa.Comparar(antes, await FotoEleventa.TomarAsync(servidor)));
    return 0;
}

/// <summary>
/// Los ajustes de inventario de <c>probar-envio-eleventa --ajuste</c>: cada uno en su transacción, como los mandará el POS, y al
/// final qué cambió en la copia y si quedó igual que un ajuste hecho a mano en eleventa.
/// </summary>
static async Task<int> ProbarAjustesAsync(ServidorEleventa servidor, CajaEnEleventa caja, List<(int Producto, decimal Diferencia)> ajustes, DateTime? hora)
{
    var antes = await FotoEleventa.TomarAsync(servidor);
    // La hora es la marca de cada ajuste: dos del mismo producto no pueden llevar la misma, así que cada uno va un segundo después.
    var marca = hora ?? DateTime.Now;
    for (var i = 0; i < ajustes.Count; i++)
    {
        var (producto, diferencia) = ajustes[i];
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var r = await EnvioEleventa.AjustarInventarioAsync(servidor, caja, new AjusteParaEleventa(producto, diferencia, marca.AddSeconds(i)));
            Console.WriteLine(r.YaEstaba
                ? $"El ajuste del producto {producto} ya estaba (ajuste {r.AjusteId}, misma hora y misma diferencia): no se escribió otra vez."
                : $"Ajustado en {reloj.Elapsed.TotalMilliseconds:N0} ms: producto {producto}, ajuste {r.AjusteId}, había {r.Habia:0.####}, "
                    + $"{(diferencia > 0 ? "+" : "−")}{Math.Abs(diferencia):0.####}, quedó en {r.Quedo:0.####}.");
        }
        catch (ChoqueConEleventa ex)
        {
            Console.Error.WriteLine($"El ajuste del producto {producto} no se escribió: {ex.Message}");
        }
    }
    var despues = await FotoEleventa.TomarAsync(servidor);
    Console.WriteLine();
    Console.WriteLine(ComparacionEleventa.Comparar(antes, despues));
    if (RevisionEnVivo.Revisar(antes, despues) is { Count: > 0 } revision)
        Console.WriteLine($"Comparado con un ajuste hecho en eleventa (✓ igual, ✗ distinto, · no se ve):\n{string.Join('\n', revision)}");
    return 0;
}

/// <summary>La clave, tecleada sin que se vea (asteriscos). Sin teclado (la entrada redirigida), null.</summary>
static string? PedirClave() => PinUsuario.LeerSinVerse("Clave del Firebird de eleventa: ");

/// <summary>Algo que no se debe ver (una clave, el código de Control Print), tecleado con asteriscos. Sin teclado, null.</summary>
static string? PedirOculto(string pregunta) => PinUsuario.LeerSinVerse(pregunta);

static async Task<int> PrepararPruebaAsync(string[] args)
{
    if (args.Contains("--help", StringComparer.OrdinalIgnoreCase) || args.Contains("-h", StringComparer.OrdinalIgnoreCase))
    {
        Console.WriteLine("""
            preparar-prueba [--salida prueba.db] [--ejemplos Ejemplos] [--reemplazar]
                La base de la prueba con una persona real: la papelería ficticia con la caja y los usuarios de prueba,
                un chat de Telegram simulado, impresiones por cobrar, y una factura XML y una nota PDF de ejemplo.
            """);
        return 0;
    }
    var salida = Opcion(args, "--salida") ?? "prueba.db";
    var ejemplos = Opcion(args, "--ejemplos") ?? "Ejemplos";
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(salida))!);
    var resultado = await GenerarFicticiosAsync(["--salida", salida, .. args.Contains("--reemplazar") ? new[] { "--reemplazar" } : []]);
    if (resultado != 0)
        return resultado;
    await using (var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={salida}")))
    {
        await BaseDeLasHerramientas.PrepararAsync(db);
        foreach (var hecho in await PreparacionPrueba.PrepararAsync(db, ejemplos))
            Console.WriteLine($"Creado: {hecho}");
        // Un solo archivo, sin el diario WAL aparte: el instalador lo copia tal cual.
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=DELETE;");
    }
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    return 0;
}

static async Task<int> PrepararCajaAsync(string[] args)
{
    var ruta = Opcion(args, "--base") ?? "ficticios.db";
    if (!File.Exists(ruta))
    {
        Console.Error.WriteLine($"No existe la base {ruta}.");
        return 1;
    }
    await using var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={ruta}"));
    await BaseDeLasHerramientas.PrepararAsync(db);
    var hecho = await PreparacionCaja.PrepararAsync(db);
    Console.WriteLine(hecho.Count == 0 ? "La base ya tenía caja y usuarios." : string.Join(Environment.NewLine, hecho.Select(h => $"Creado: {h}")));
    return 0;
}

static bool PrepararSalida(string salida, bool reemplazar)
{
    if (!File.Exists(salida))
        return true;
    if (!reemplazar)
    {
        Console.Error.WriteLine($"Ya existe {salida}. Usa --reemplazar para sobrescribirla.");
        return false;
    }
    foreach (var archivo in new[] { salida, salida + "-wal", salida + "-shm" })
        File.Delete(archivo);
    return true;
}

static async Task<int> DiagnosticoAsync(string[] args)
{
    var ruta = Opcion(args, "--base") ?? "ficticios.db";
    var salida = Opcion(args, "--salida") ?? "diagnostico.xlsx";
    if (!File.Exists(ruta))
    {
        Console.Error.WriteLine($"No existe la base {ruta}.");
        return 1;
    }

    Console.WriteLine($"Analizando {ruta}…");
    DatosDiagnostico datos;
    await using (var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={ruta}")))
    {
        await BaseDeLasHerramientas.PrepararAsync(db);
        datos = await DatosDiagnostico.CargarAsync(db);
    }
    if (Opcion(args, "--desde") is { } desde)
        datos = datos.Desde(DateOnly.Parse(desde, CultureInfo.InvariantCulture));
    if (datos.Ventas.Count == 0)
    {
        Console.Error.WriteLine("La base no tiene ventas que analizar.");
        return 1;
    }

    var analisis = new Analisis(datos);
    LibroDiagnostico.Guardar(analisis, salida, Path.GetFileName(ruta));

    Console.WriteLine();
    foreach (var fila in analisis.Resumen().Where(f => f.Concepto.Length > 0))
    {
        var valor = fila.Valor switch
        {
            decimal d when fila.Formato == Formato.Dinero => d.ToString("C0"),
            decimal d when fila.Formato == Formato.Porcentaje => d.ToString("P1"),
            decimal d => d.ToString("N1"),
            int i => i.ToString("N0"),
            DateTime f => f.ToString("dd/MM/yyyy"),
            var v => v?.ToString() ?? "",
        };
        Console.WriteLine($"  {fila.Concepto,-42} {valor,16}");
    }
    Console.WriteLine($"\nDiagnóstico: {Path.GetFullPath(salida)}");
    return 0;
}

static async Task<int> GenerarFicticiosAsync(string[] args)
{
    var salida = Opcion(args, "--salida") ?? "ficticios.db";
    var semilla = int.Parse(Opcion(args, "--semilla") ?? "2026", CultureInfo.InvariantCulture);
    if (!PrepararSalida(salida, args.Contains("--reemplazar")))
        return 1;

    var opciones = new OpcionesFicticios { Semilla = semilla };
    Console.WriteLine($"Generando datos ficticios (semilla {semilla})…");
    var datos = GeneradorFicticios.Generar(opciones);

    // Reloj fijo: con la misma semilla, la base sale idéntica.
    var cierre = new DateTimeOffset(HoraMexico.AUtc(opciones.UltimoDia.ToDateTime(new TimeOnly(22, 0))));
    await using (var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={salida}")) { Reloj = new RelojFijo(cierre) })
    {
        await BaseDeLasHerramientas.PrepararAsync(db);
        await GuardadoLote.GuardarAsync(datos, db);
    }

    var lineas = datos.Ventas.Sum(v => v.Lineas.Count);
    var dias = datos.Ventas.Select(v => HoraMexico.ALocal(v.FechaUtc).Date).Distinct().Count();
    Console.WriteLine($"""

        Base creada: {Path.GetFullPath(salida)}

        Catálogo
          Productos       {datos.Productos.Count,8:N0}
          Variantes       {datos.Variantes.Count,8:N0}
          Presentaciones  {datos.Presentaciones.Count,8:N0}
          Códigos         {datos.Codigos.Count,8:N0}
          Precios         {datos.Precios.Count,8:N0}
          Marcas          {datos.Marcas.Count,8:N0}
          Proveedores     {datos.Proveedores.Count,8:N0}

        Ventas ({opciones.UltimoDia.AddDays(1 - opciones.Dias):d} a {opciones.UltimoDia:d})
          Tickets         {datos.Ventas.Count,8:N0}  ({(double)datos.Ventas.Count / dias:N0} por día abierto)
          Líneas          {lineas,8:N0}
          Total           {datos.VentasCentavos / 100m,14:C0}

        Inventario al cierre
          Variantes       {datos.Movimientos.Count,8:N0}
          Valor a costo   {datos.ValorInventarioCentavos / 100m,14:C0}

        Puesto a propósito para el diagnóstico
          Sin movimiento  {datos.Resumen.SinMovimiento.Count,8:N0}
          Sin código      {datos.Resumen.SinCodigo.Count,8:N0}
          Precio < costo  {datos.Resumen.PrecioBajoCosto.Count,8:N0}
          Duplicados      {datos.Resumen.Duplicados.Count,8:N0}
        """);
    return 0;
}

static async Task<int> ProbarImpresoraTicketsAsync(string[] args)
{
    var texto = Opcion(args, "--impresora");
    if (texto is null || !Uri.TryCreate(texto.Contains("://") ? texto : $"tcp://{texto}", UriKind.Absolute, out var uri) || uri.Host.Length == 0)
    {
        Console.Error.WriteLine("Indica la impresora de tickets con --impresora: su IP (por ejemplo 192.168.1.100) o IP:puerto.");
        return 1;
    }
    var puerto = uri.Port > 0 ? uri.Port : 9100;
    var pc = Environment.MachineName;
    Console.WriteLine($"""
        La impresora de tickets en {uri.Host}:{puerto}, desde {pc}. En cada vuelta salen dos tickets de prueba, cada uno
        por su conexión, como los manda la caja. Para probar desde las dos cajas, abre esto también en la otra y den Enter
        al mismo tiempo.
        """);
    foreach (var vuelta in PruebaImpresoraTickets.Vueltas)
    {
        Console.WriteLine();
        var separacion = vuelta.Separacion > TimeSpan.Zero ? $" ({vuelta.Separacion.TotalMilliseconds:N0} ms entre uno y otro)" : "";
        Console.Write($"Enter para mandarlos {vuelta.Nombre}{separacion}; «fin» para terminar: ");
        if (Console.ReadLine()?.Trim() is not { } respuesta || respuesta.Equals("fin", StringComparison.OrdinalIgnoreCase))
            return 0;
        var resultados = await PruebaImpresoraTickets.ProbarAsync(() => new ImpresoraRed(uri.Host, puerto), pc, vuelta, 2, TimeProvider.System);
        foreach (var linea in PruebaImpresoraTickets.Describir(resultados))
            Console.WriteLine(linea);
    }
    Console.WriteLine();
    Console.WriteLine("Listo. Anota en la guía qué salió en cada vuelta.");
    return 0;
}

static async Task<int> ProbarLectorAsync(string[] args)
{
    var puertos = new PapeleriaPos.Interfaz.PuertosDelSistema();
    if (args.Contains("--puertos", StringComparer.OrdinalIgnoreCase))
    {
        Console.WriteLine(PruebaLectorPuerto.Puertos(puertos.Nombres()));
        return 0;
    }
    if (!args.Contains("--puerto", StringComparer.OrdinalIgnoreCase))
        return ProbarLector();
    var (ajustes, problema) = PruebaLectorPuerto.Ajustes(args);
    if (ajustes is null)
    {
        Console.Error.WriteLine(problema);
        return 1;
    }
    if (Console.IsInputRedirected)
    {
        Console.Error.WriteLine("probar-lector necesita la consola: ábrelo con scripts\\probar-lector.cmd --puerto COM3.");
        return 1;
    }
    return await ProbarLectorPorPuertoAsync(ajustes, puertos);
}

/// <summary>
/// probar-lector --puerto: el lector por puerto COM, con la lectura de la caja (LectorPorPuerto). Lo que llega se escribe desde el
/// hilo del lector; aquí solo se espera Esc.
/// </summary>
static async Task<int> ProbarLectorPorPuertoAsync(PapeleriaPos.Interfaz.AjustesLector ajustes, PapeleriaPos.Interfaz.IPuertosSerie puertos)
{
    Console.WriteLine(PruebaLectorPuerto.Puertos(puertos.Nombres()));
    Console.WriteLine($"Abriendo {ajustes.Resumen}…");
    var lecturas = new List<PapeleriaPos.Interfaz.Lectura>();
    var consola = new object();
    var anterior = TimeSpan.Zero;
    await using var lector = new PapeleriaPos.Interfaz.LectorPorPuerto(ajustes, null, puertos);
    lector.CambioDeEstado += () =>
    {
        lock (consola)
            Console.WriteLine(PruebaLectorPuerto.Estado(lector.Estado, ajustes, lector.Reintento));
    };
    lector.Pedazo += (bytes, hora) =>
    {
        lock (consola)
        {
            Console.WriteLine(PruebaLectorPuerto.Pedazo(bytes, anterior == TimeSpan.Zero ? TimeSpan.Zero : hora - anterior));
            anterior = hora;
        }
    };
    lector.Actividad += () =>
    {
        lock (consola)
        {
            foreach (var lectura in lector.Ultimas.Where(l => !lecturas.Contains(l)).Reverse())
            {
                lecturas.Add(lectura);
                foreach (var linea in PruebaLectorPuerto.Describir(lectura))
                    Console.WriteLine(linea);
                Console.WriteLine();
                anterior = TimeSpan.Zero;
            }
        }
    };
    lector.Iniciar();
    while (Console.ReadKey(intercept: true).Key != ConsoleKey.Escape)
    {
    }
    var errores = lector.ErroresDeLinea;
    await lector.DisposeAsync();
    lock (consola)
    {
        Console.WriteLine();
        foreach (var linea in PruebaLectorPuerto.Resumen(lecturas, ajustes, errores))
            Console.WriteLine(linea);
    }
    return 0;
}

static int ProbarLector()
{
    if (Console.IsInputRedirected)
    {
        Console.Error.WriteLine("probar-lector necesita la consola: ábrelo con scripts\\probar-lector.cmd.");
        return 1;
    }
    Console.WriteLine($"""
        Escanea con el lector códigos de barras, uno por uno, también uno de 11 cifras. Para comparar, teclea un código a
        mano y Enter. Aquí no se vende nada. Esc para terminar.

        """);
    var reloj = System.Diagnostics.Stopwatch.StartNew();
    var codigos = new List<PruebaLector.Codigo>();
    var teclas = new List<PruebaLector.Tecla>();
    while (Console.ReadKey(intercept: true) is var tecla && tecla.Key != ConsoleKey.Escape)
    {
        var hora = reloj.Elapsed;
        if (tecla.Key == ConsoleKey.Enter)
        {
            if (teclas.Count == 0)
                continue;
            var codigo = PruebaLector.Medir(teclas, hora);
            teclas.Clear();
            codigos.Add(codigo);
            foreach (var linea in PruebaLector.Describir(codigo))
                Console.WriteLine(linea);
            Console.WriteLine();
        }
        else if (tecla.KeyChar != '\0')
        {
            teclas.Add(new PruebaLector.Tecla(tecla.KeyChar, hora));
        }
    }
    foreach (var linea in PruebaLector.Resumen(codigos))
        Console.WriteLine(linea);
    return 0;
}

static async Task<int> SimularCajasAsync(string[] args)
{
    if (OpcionesSimulador.Leer(args, out var error) is not { } opciones)
    {
        Console.Error.WriteLine(error);
        return 2;
    }
    var url = Opcion(args, "--servicio");
    var ejecutable = Opcion(args, "--iniciar-servicio");
    if ((url is null) == (ejecutable is null))
    {
        Console.Error.WriteLine("Indica --servicio <url> (un servicio de prueba que ya corre) o --iniciar-servicio <ruta del servicio> (arranca uno "
            + "propio, con una copia de la base de prueba).");
        return 2;
    }
    Uri? servicio = null;
    if (url is not null && !Uri.TryCreate(url.EndsWith('/') ? url : url + "/", UriKind.Absolute, out servicio))
    {
        Console.Error.WriteLine($"No entiendo la dirección del servicio «{url}» (por ejemplo, http://192.168.1.10:5180).");
        return 2;
    }
    var carpeta = Path.Combine(Path.GetTempPath(), $"simulador-cajas-{Guid.NewGuid():N}");
    Directory.CreateDirectory(carpeta);
    ServicioLocal? propio = null;
    try
    {
        string? baseDeDatos = null, descripcion = null;
        if (ejecutable is not null)
        {
            baseDeDatos = Path.Combine(carpeta, "pos.db");
            var catalogoPor = 1;
            if (Opcion(args, "--catalogo-por") is { } por && (!int.TryParse(por, out catalogoPor) || catalogoPor is < 1 or > 10))
            {
                Console.Error.WriteLine("--catalogo-por va de 1 a 10 (4 deja la papelería ficticia del tamaño del catálogo de la tienda).");
                return 2;
            }
            descripcion = await BaseDePrueba.PrepararAsync(baseDeDatos, Opcion(args, "--base"), carpeta, Console.Out, catalogoPor);
            int? nucleos = null;
            if (Opcion(args, "--nucleos") is { } texto)
            {
                if (!int.TryParse(texto, out var n) || n < 1 || n > Environment.ProcessorCount)
                {
                    Console.Error.WriteLine($"--nucleos va de 1 a {Environment.ProcessorCount}.");
                    return 2;
                }
                nucleos = n;
                descripcion += $"; el servicio, con {n} {(n == 1 ? "núcleo" : "núcleos")} de esta PC (su afinidad y DOTNET_PROCESSOR_COUNT), para parecerse a la caja principal";
            }
            var bandeja = args.Contains("--bandeja-central");
            if (bandeja)
                descripcion += "; con la bandeja del central encendida (sus disparadores)";
            Console.WriteLine("Arrancando el servicio…");
            propio = await ServicioLocal.IniciarAsync(ejecutable, baseDeDatos, carpeta, nucleos, bandeja);
            servicio = propio.Url;
        }
        System.Diagnostics.Process? proceso = propio?.Proceso;
        if (proceso is null && int.TryParse(Opcion(args, "--pid"), out var pid))
        {
            try
            {
                proceso = System.Diagnostics.Process.GetProcessById(pid);
            }
            catch (ArgumentException)
            {
                Console.Error.WriteLine($"No hay un proceso {pid}: la memoria del servicio no se mide.");
            }
        }
        var simulador = new SimuladorCajas(opciones, servicio!, fondo => PapeleriaPos.Interfaz.RedCaja.Manejador(TimeSpan.FromSeconds(fondo ? 3 : 2)))
        {
            Salida = Console.Out, Proceso = proceso, ServicioPropio = propio is not null,
            DescripcionDeLaBase = descripcion ?? "la del servicio de prueba",
            Base = baseDeDatos is null ? null : () => new PosDbContext(BaseDeDatos.Opciones($"Data Source={baseDeDatos};Pooling=False")),
            Carpeta = Path.Combine(carpeta, "cajas"),
        };
        var resultado = await simulador.CorrerAsync();
        // Los PIN no van al informe (aunque sean los de la base de prueba).
        var comando = "simular-cajas " + string.Join(' ', args.Select((a, i) =>
            i > 0 && args[i - 1] is "--dueno" or "--cajero" or "--encargado" ? a.Split(':')[0] + ":****" : a.Contains(' ') ? $"\"{a}\"" : a));
        var informe = Informe.Markdown(resultado, comando);
        if (baseDeDatos is not null && args.Contains("--bandeja-central"))
        {
            await using var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={baseDeDatos};Pooling=False"));
            var porTabla = await db.PorSubir.GroupBy(p => p.Tabla).Select(g => new { Tabla = g.Key, Filas = g.Count() })
                .OrderByDescending(t => t.Filas).ToListAsync();
            informe += $"\n## Bandeja del central\n\nAl terminar, {porTabla.Sum(t => t.Filas):N0} filas por subir: "
                + string.Join(", ", porTabla.Select(t => $"{t.Tabla} {t.Filas:N0}")) + ".\n";
        }
        Console.WriteLine();
        Console.WriteLine(informe);
        if (Opcion(args, "--salida") is { } salida)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(salida))!);
            await File.WriteAllTextAsync(salida, informe);
            Console.WriteLine($"El informe quedó en {Path.GetFullPath(salida)}");
        }
        return resultado.Paso ? 0 : 1;
    }
    catch (InvalidOperationException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 2;
    }
    finally
    {
        if (propio is not null)
            await propio.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(carpeta, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"No se pudo borrar la carpeta temporal {carpeta}: {ex.Message}");
        }
    }
}

static async Task<int> SimularCentralAsync(string[] args)
{
    var ejecutable = Opcion(args, "--iniciar-servicio");
    if (ejecutable is null)
    {
        Console.Error.WriteLine("Indica --iniciar-servicio <ruta de PapeleriaPos.Servicio>.");
        return 2;
    }
    var cajas = int.TryParse(Opcion(args, "--cajas"), out var c) && c > 0 ? c : 2;
    var tickets = int.TryParse(Opcion(args, "--tickets"), out var t) && t > 0 ? t : 15;
    var semilla = int.TryParse(Opcion(args, "--semilla"), out var s) ? s : 2026;
    var sembrar = !args.Contains("--sin-diferencia-sembrada");
    var resultado = await SimuladorCentral.CorrerAsync(new OpcionesSimuladorCentral
    {
        Servicio = ejecutable,
        CajasPorSucursal = cajas,
        Tickets = tickets,
        Semilla = semilla,
        SembrarDiferencia = sembrar,
    }, Console.Out);
    var informe = SimuladorCentral.InformeMarkdown(resultado);
    Console.WriteLine();
    Console.WriteLine(informe);
    if (Opcion(args, "--salida") is { } salida)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(salida))!);
        await File.WriteAllTextAsync(salida, informe);
        Console.WriteLine($"El informe quedó en {Path.GetFullPath(salida)}");
    }
    return resultado.Paso ? 0 : 1;
}

static string? Opcion(string[] args, string nombre)
{
    var i = Array.IndexOf(args, nombre);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

static async Task<int> ImportarControlPrintAsync(string[] args)
{
    var ruta = Opcion(args, "--base") ?? "pos.db";
    var origen = Opcion(args, "--control-print") ?? ImportacionControlPrint.RutaPorOmision;
    if (!File.Exists(ruta) || !File.Exists(origen))
    {
        Console.Error.WriteLine($"No existe {(File.Exists(ruta) ? origen : ruta)}.");
        return 1;
    }
    var costos = ImportacionControlPrint.LeerCostos(origen);
    await using var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={ruta}"));
    await BaseDeLasHerramientas.PrepararAsync(db);
    var registro = ImpresionesDelPos.Registro(db);
    var sucursales = await db.Sucursales.ToListAsync();
    foreach (var sucursal in sucursales)
    {
        await registro.GuardarCostosAsync(sucursal.Id, costos);
        Console.WriteLine($"Costos de impresión copiados a {sucursal.Nombre}.");
    }
    // La impresora es de una sucursal: con varias, su IP se escribe en Configuración → Impresoras e impresiones. Es la WF-6590 que lee
    // Control Print: la primera de la sucursal (2026-11-03: la sucursal puede tener varias).
    if (ImportacionControlPrint.LeerImpresora(origen) is { } host)
    {
        if (sucursales.Count == 1)
        {
            var impresoras = ImpresionesDelPos.Impresora(db);
            var primera = (await impresoras.PrimeraAsync(sucursales[0].Id, crear: true))!;
            await impresoras.CambiarAsync(primera, new PapeleriaPos.Impresiones.Contratos.ConfiguracionImpresoraDto(host, primera.AvisoTintaPorcentaje,
                primera.MinutosEntreLecturas), nombre: null, activa: null);
            Console.WriteLine($"La caja principal leerá la impresora {primera.Numero} ({primera.Nombre}) de {sucursales[0].Nombre}, la misma que lee Control Print.");
        }
        else
        {
            Console.WriteLine("Hay varias sucursales: escribe la IP de la impresora en Configuración → Impresoras e impresiones de la que la tiene.");
        }
    }
    return 0;
}

/// <summary>
/// importar-historial-control-print (2026-11-28; docs/propuestas/servicios-en-las-impresiones.md): lo de una recopilación de Control Print, a la
/// base del POS, solo para consultar. Lo hace HistorialDeControlPrint, del módulo.
/// </summary>
static async Task<int> ImportarHistorialControlPrintAsync(string[] args)
{
    var ruta = Opcion(args, "--base") ?? "pos.db";
    var carpeta = Opcion(args, "--carpeta") ?? UltimaRecopilacion(OpcionesRecopilacion.SalidaPorOmision);
    if (carpeta is null)
    {
        Console.Error.WriteLine($"No hay recopilaciones en {OpcionesRecopilacion.SalidaPorOmision}: corre antes recopilar-control-print, o di cuál con --carpeta.");
        return 1;
    }
    var archivo = File.Exists(carpeta) ? carpeta : Path.Combine(carpeta, "control-print.db");
    if (!File.Exists(ruta) || !File.Exists(archivo))
    {
        Console.Error.WriteLine($"No existe {(File.Exists(ruta) ? archivo : ruta)}.");
        return 1;
    }
    var trabajos = HistorialDeControlPrint.Leer(archivo);
    await using var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={ruta}"));
    await BaseDeLasHerramientas.PrepararAsync(db);
    var clave = Opcion(args, "--sucursal");
    var (sucursal, error) = await BaseDeLasHerramientas.SucursalAsync(db, clave);
    if (sucursal is null)
    {
        Console.Error.WriteLine(error);
        return 1;
    }
    var r = await HistorialDeControlPrint.GuardarAsync(db, sucursal.Id, trabajos, DateTime.UtcNow);
    var dias = r.DesdeUtc is { } desde && r.HastaUtc is { } hasta
        ? $", del {HoraMexico.ALocal(desde):yyyy-MM-dd} al {HoraMexico.ALocal(hasta):yyyy-MM-dd}" : "";
    Console.WriteLine($"Historial de Control Print en {sucursal.Nombre}: {r.Nuevos:N0} nuevos y {r.AlDia:N0} puestos al día{dias}.");
    Console.WriteLine("Se ven en el Excel de Reportes › Impresiones por período (hoja «Servicios reconocidos»).");
    return 0;
}

/// <summary>
/// analizar-control-print (docs/impresion.md, «Lo que solo dicen los datos, la tienda o Windows»): el informe de una recopilación de Control
/// Print. Lo hace AnalisisControlPrint, del módulo; aquí solo cuál recopilación, los costos del POS (con --base) y dónde se deja.
/// </summary>
static async Task<int> AnalizarControlPrintAsync(string[] args)
{
    var carpeta = Opcion(args, "--carpeta") ?? UltimaRecopilacion(OpcionesRecopilacion.SalidaPorOmision);
    if (carpeta is null)
    {
        Console.Error.WriteLine($"No hay recopilaciones en {OpcionesRecopilacion.SalidaPorOmision}: corre antes recopilar-control-print, o di cuál con --carpeta.");
        return 1;
    }
    var archivo = File.Exists(carpeta) ? carpeta : Path.Combine(carpeta, "control-print.db");
    if (!File.Exists(archivo))
    {
        Console.Error.WriteLine($"No existe {archivo}.");
        return 1;
    }
    PapeleriaPos.Impresiones.Medicion.CostSettings? delPos = null;
    string? deDonde = null;
    if (Opcion(args, "--base") is { } ruta)
    {
        if (!File.Exists(ruta))
        {
            Console.Error.WriteLine($"No existe {ruta}.");
            return 1;
        }
        // Solo se leen los costos: la base se abre de solo lectura.
        await using var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={ruta};Mode=ReadOnly;Pooling=False"));
        var clave = Opcion(args, "--sucursal");
        // Como en cargar-control-print: con varias no se toma la primera (revisión del PR #265). La base va de solo lectura y puede ser de
        // antes de la fila de la instalación, por eso se pide la clave.
        var (sucursal, error) = await BaseDeLasHerramientas.SucursalAsync(db, clave);
        if (sucursal is null)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        delPos = await ImpresionesDelPos.Registro(db).CostosAsync(sucursal.Id);
        deDonde = $"{Path.GetFileName(ruta)}, sucursal {sucursal.Clave}";
    }
    IReadOnlyList<VentaDeEleventa>? ventas = null;
    if (Opcion(args, "--eleventa") is { } deEleventa)
    {
        if (!File.Exists(deEleventa))
        {
            Console.Error.WriteLine($"No existe {deEleventa}.");
            return 1;
        }
        ventas = AnalisisControlPrint.LeerVentasDeEleventa(deEleventa);
    }
    var informe = AnalisisControlPrint.Analizar(archivo, delPos, deDonde, ventas);
    var salida = Opcion(args, "--salida") ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(archivo))!, "analisis.md");
    await File.WriteAllTextAsync(salida, informe);
    Console.WriteLine(informe);
    Console.WriteLine($"Quedó en {salida}. Son datos de la tienda: no van al repositorio.");
    return 0;
}

/// <summary>La recopilación más nueva (su carpeta, con la fecha en el nombre) que tenga su control-print.db; vacío si no hay.</summary>
static string? UltimaRecopilacion(string raiz) =>
    Directory.Exists(raiz)
        ? Directory.GetDirectories(raiz).Where(c => File.Exists(Path.Combine(c, "control-print.db")))
            .OrderByDescending(c => Path.GetFileName(c), StringComparer.Ordinal).FirstOrDefault()
        : null;

/// <summary>
/// diagnosticar-driver (2026-11-29; docs/propuestas/cotizar-con-el-driver.md): el cuadro del driver de una cola, una y otra vez, y qué cambia.
/// Lo hace DiagnosticoDelDriver; el cuadro, PreferenciasDelDriver, en un hilo STA (el del cuadro), con la consola como dueña.
/// </summary>
static int DiagnosticarDriver(string[] args)
{
    if (!OperatingSystem.IsWindows())
    {
        Console.Error.WriteLine("diagnosticar-driver es para Windows: abre el cuadro del driver de una impresora de esa PC.");
        return 2;
    }
    if (Opcion(args, "--cola") is not { Length: > 0 } cola)
    {
        Console.Error.WriteLine("Di qué cola: --cola \"<nombre>\" (como sale en Configuración › Impresoras y escáneres de Windows).");
        return 2;
    }
    var raiz = Opcion(args, "--salida")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents", "TPV", "impresoras-diagnostico");
    var carpeta = Path.Combine(raiz, DateTime.Now.ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture) + "-driver");
    return CorrerDiagnosticoDelDriver(cola, carpeta);
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static int CorrerDiagnosticoDelDriver(string cola, string carpeta)
{
    var codigo = 0;
    var hilo = new Thread(() =>
    {
        try
        {
            var consola = GetConsoleWindow();
            // Las lambdas no heredan el «solo Windows» de esta función (CA1416): quien la llama ya revisó que es Windows.
#pragma warning disable CA1416
            var diagnostico = new PapeleriaPos.Herramientas.Impresoras.DiagnosticoDelDriver(cola, carpeta, Console.Out,
                inicial => PapeleriaPos.Impresiones.Medicion.PreferenciasDelDriver.Abrir(consola, cola, inicial),
                dm => PapeleriaPos.Impresiones.Medicion.PreferenciasDelDriver.PrintTicket(cola, dm),
                () => PapeleriaPos.Impresiones.Medicion.PreferenciasDelDriver.DeLaCola(cola));
#pragma warning restore CA1416
            diagnostico.EjecutarAsync(pregunta =>
            {
                Console.Write(pregunta);
                return Task.FromResult(Console.ReadLine());
            }).GetAwaiter().GetResult();
        }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine(ex.Message);
            codigo = 1;
        }
    });
    hilo.SetApartmentState(ApartmentState.STA);
    hilo.Start();
    hilo.Join();
    return codigo;
}

[System.Runtime.InteropServices.DllImport("kernel32.dll")]
static extern IntPtr GetConsoleWindow();

/// <summary>
/// diagnosticar-impresoras (docs/pruebas-en-tienda.md, «Varias impresoras y Control Print en la caja principal»): lo que contesta cada
/// impresora por la red, solo leyendo (GET de SNMP y su página de estado). Lo hace DiagnosticoImpresora, del módulo; aquí solo la red, la
/// carpeta y Ctrl+C. Nunca se corre entre semana contra la tienda.
/// </summary>
static async Task<int> DiagnosticarImpresorasAsync(string[] args)
{
    var ips = new List<string>();
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == "--ip" && i + 1 < args.Length)
            ips.Add(args[++i].Trim());
    }
    if (ips.Count == 0 || ips.Any(ip => ip.Length == 0))
    {
        Console.Error.WriteLine("Di qué impresoras: --ip <IP> (una vez por impresora).");
        return 2;
    }
    var raiz = Opcion(args, "--salida") ?? (OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents", "TPV", "impresoras-diagnostico")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "impresoras-diagnostico"));
    if (args.Contains("--antes-y-despues"))
        return await AntesYDespuesAsync(ips, raiz, args);
    var carpeta = Path.Combine(raiz, DateTime.Now.ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture));
    Directory.CreateDirectory(carpeta);
    using var alto = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = !alto.IsCancellationRequested;
        alto.Cancel();
    };
    var informe = new System.Text.StringBuilder($"# Las impresoras por la red ({DateTime.Now:yyyy-MM-dd HH:mm})\n\n"
        + "Solo se leyó: preguntas SNMP (GET) y la página de estado de cada una. Son datos de la tienda: no van al repositorio.\n\n");
    try
    {
        foreach (var ip in ips)
        {
            Console.WriteLine($"Leyendo {ip} (solo leer: SNMP y su página de estado)…");
            var resultado = await PapeleriaPos.Impresiones.Medicion.DiagnosticoImpresora.LeerAsync(ip,
                (oid, ct) => PapeleriaPos.Impresiones.Medicion.SnmpClient.GetAsync(ip, oid, ct: ct),
                ct => PapeleriaPos.Impresiones.Medicion.PrinterStatusReader.StatusPageAsync(ip, ct), alto.Token);
            var texto = PapeleriaPos.Impresiones.Medicion.DiagnosticoImpresora.Informe(resultado);
            Console.WriteLine(texto);
            informe.AppendLine(texto);
        }
    }
    catch (OperationCanceledException)
    {
        Console.WriteLine("Detenido: lo leído hasta aquí se guarda.");
    }
    var ruta = Path.Combine(carpeta, "impresoras.md");
    await File.WriteAllTextAsync(ruta, informe.ToString());
    Console.WriteLine($"Quedó en {ruta}.");
    return 0;
}

/// <summary>
/// diagnosticar-impresoras --antes-y-despues (docs/pruebas-en-tienda.md, «Antes y después: celular, copias y escaneos»): una foto de cada
/// impresora antes y otra después de cada acción, solo leyendo. Lo hace AntesYDespues (PapeleriaPos.Herramientas.Impresoras); aquí solo
/// la consola, la carpeta y Ctrl+C (la primera vez termina con orden y guarda; la segunda sale ya).
/// </summary>
static async Task<int> AntesYDespuesAsync(List<string> ips, string raiz, string[] args)
{
    var espera = TimeSpan.FromSeconds(5);
    if (Opcion(args, "--espera") is { } textoEspera)
    {
        if (!int.TryParse(textoEspera, NumberStyles.None, CultureInfo.InvariantCulture, out var segundos) || segundos > 120)
        {
            Console.Error.WriteLine("--espera va en segundos, de 0 a 120.");
            return 2;
        }
        espera = TimeSpan.FromSeconds(segundos);
    }
    var carpeta = Path.Combine(raiz, DateTime.Now.ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture) + "-antes-y-despues");
    using var detener = new CancellationTokenSource();
    void AlOprimirCtrlC(object? _, ConsoleCancelEventArgs e)
    {
        if (detener.IsCancellationRequested)
            return;
        e.Cancel = true;
        detener.Cancel();
        Console.Error.WriteLine();
        Console.Error.WriteLine("Terminando y guardando… (otra vez Ctrl+C para salir ya)");
    }
    Console.CancelKeyPress += AlOprimirCtrlC;
    var clientes = ips.Select(_ => PapeleriaPos.Herramientas.Impresoras.LectorImpresora.ClienteParaLaTienda()).ToList();
    try
    {
        var lectores = ips.Zip(clientes, (ip, http) => new PapeleriaPos.Herramientas.Impresoras.LectorImpresora(ip, http, TimeProvider.System)).ToList();
        var sesion = new PapeleriaPos.Herramientas.Impresoras.AntesYDespues(lectores, carpeta, Console.Out, TimeProvider.System,
            new PapeleriaPos.Herramientas.Impresoras.OpcionesAntesYDespues
            {
                VigilarIpp = args.Contains("--vigilar-ipp"), VigilarEstado = args.Contains("--vigilar-estado"), Espera = espera,
            });
        // Console.ReadLine no se deja cancelar: se espera en otro hilo y Ctrl+C deja de esperarlo.
        return await sesion.EjecutarAsync(ct => Task.Run(Console.ReadLine, CancellationToken.None).WaitAsync(ct), detener.Token);
    }
    finally
    {
        Console.CancelKeyPress -= AlOprimirCtrlC;
        foreach (var http in clientes)
            http.Dispose();
    }
}

/// <summary>
/// recopilar-control-print (docs/impresion.md, «Recopilar los datos de Control Print»): todo lo hace RecopilacionControlPrint, del
/// módulo; aquí solo el teclado. El código se teclea sin que se vea (o sale de la variable CONTROLPRINT_CODIGO, solo para las
/// pruebas y la automatización): nunca va en la línea de comandos (se quedaría en el historial y en la lista de procesos), y
/// por lo mismo la variable no se ofrece para correrlo a mano. Ctrl+C detiene con orden la primera vez (lo
/// recopilado se queda y se puede seguir); la segunda, o mientras se escribe el código, sale ya.
/// </summary>
static async Task<int> RecopilarControlPrintAsync(string[] args)
{
    if (OpcionesRecopilacion.Leer(args, out var error) is not { } opciones)
    {
        Console.Error.WriteLine(error);
        return 2;
    }
    var escribiendoCodigo = false;
    var codigo = Environment.GetEnvironmentVariable(OpcionesRecopilacion.VariableCodigo) is { Length: > 0 } variable
        ? new CodigoDeConexion(() => variable, false, $"de la variable {OpcionesRecopilacion.VariableCodigo}")
        : new CodigoDeConexion(() =>
        {
            escribiendoCodigo = true;
            try
            {
                return PedirOculto("Código de conexión: ");
            }
            finally
            {
                escribiendoCodigo = false;
            }
        }, !Console.IsInputRedirected);
    using var detener = new CancellationTokenSource();
    void AlOprimirCtrlC(object? _, ConsoleCancelEventArgs e)
    {
        if (escribiendoCodigo || detener.IsCancellationRequested)
            return;
        e.Cancel = true;
        detener.Cancel();
        Console.Error.WriteLine();
        Console.Error.WriteLine("Deteniendo… (otra vez Ctrl+C para salir ya)");
    }
    Console.CancelKeyPress += AlOprimirCtrlC;
    try
    {
        return await RecopilacionControlPrint.EjecutarAsync(opciones, codigo, Console.Out, detener.Token);
    }
    finally
    {
        Console.CancelKeyPress -= AlOprimirCtrlC;
    }
}

static async Task<int> AplicarDepuracionAsync(string[] args)
{
    if (Opcion(args, "--desde") is not { } desde || Opcion(args, "--base") is not { } destino || !File.Exists(desde) || !File.Exists(destino))
    {
        Console.Error.WriteLine("Indica la base donde se depuró (--desde) y la importación nueva (--base); las dos deben existir.");
        return 1;
    }
    List<DecisionDepuracion> decisiones;
    await using (var anterior = new PosDbContext(BaseDeDatos.Opciones($"Data Source={desde};Mode=ReadOnly")))
        decisiones = await anterior.DecisionesDepuracion.AsNoTracking().ToListAsync();
    await using var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={destino}"));
    await BaseDeLasHerramientas.PrepararAsync(db);
    var (aplicadas, omitidas) = await new RegistroDepuracion(db).RepetirAsync(decisiones);
    Console.WriteLine($"Decisiones aplicadas: {aplicadas} de {decisiones.Count}.");
    foreach (var o in omitidas)
        Console.WriteLine($"  Omitida: {o}");
    return 0;
}
