using System.Diagnostics;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using PapeleriaPos.Pruebas.Interfaz;

namespace PapeleriaPos.Pruebas.Instalacion;

/// <summary>
/// Contratos y comprobaciones ejecutables de los guiones de instalación del servidor central
/// (<c>instalacion/central/</c>): envoltorio seguro sin secretos en <c>cmdline</c>, validación de IP,
/// paquetes <c>tzdata</c>/<c>libicu</c>, limpieza de <c>ufw</c> con <c>wt0</c>, CA efímera + hoja <c>.pfx</c>,
/// coordinación con <c>litestream.service</c> y lectura segura de <c>.env</c>.
/// </summary>
public sealed class InstalacionCentralTests
{
    private static string CarpetaCentral => Path.Combine(ServicioJsonTests.RaizDelRepositorio(), "instalacion", "central");

    private static string Leer(string archivo) => File.ReadAllText(Path.Combine(CarpetaCentral, archivo));

    [Fact]
    public void Las_hojas_usan_el_envoltorio_seguro_y_nunca_env_con_xargs()
    {
        foreach (var doc in new[] { "hoja-administracion.md", "reponer-contrasena.md" })
        {
            var texto = Leer(doc);
            Assert.DoesNotContain("xargs", texto);
            Assert.DoesNotContain("env $(grep", texto);
            Assert.Contains("/usr/local/bin/papeleria-central-ctl", texto);
        }

        var instalar = Leer("instalar-central.sh");
        Assert.Contains("papeleria-central-ctl", instalar);
        Assert.Contains("/usr/local/bin/papeleria-central-ctl", instalar);

        var ctl = Leer("papeleria-central-ctl");
        Assert.Contains("exec \"${BINARIO}\" \"$@\"", ctl);
        Assert.Contains("runuser -u \"${USUARIO}\"", ctl);
    }

    [Fact]
    public void Instalar_central_cubre_tzdata_libicu_ufw_y_ca_efimera()
    {
        var instalar = Leer("instalar-central.sh");
        Assert.Contains("tzdata", instalar);
        Assert.Contains("libicuuc", instalar);
        Assert.Contains("ufw delete allow 22/tcp", instalar);
        Assert.Contains("validar_ip", instalar);
        Assert.Contains("CA:TRUE, pathlen:0", instalar);
        Assert.Contains("CA:FALSE", instalar);
        Assert.Contains("extendedKeyUsage = serverAuth", instalar);
        Assert.Contains("rm -f \"${tmp_dir}/ca.key\"", instalar);
        Assert.Contains("openssl verify -CAfile", instalar);
        Assert.Contains("/opt/papeleriapos-central-scripts", instalar);
    }

    [Fact]
    public void Restaurar_y_actualizar_coordinan_litestream_y_vigilar_normaliza_url()
    {
        var restaurar = Leer("restaurar-central.sh");
        var idxCrearDir = restaurar.IndexOf("install -d -o \"${USUARIO}\" -g \"${GRUPO}\" -m 0700 \"${DIR_DATOS}\"", StringComparison.Ordinal);
        var idxInstalarBase = restaurar.IndexOf("install -o \"${USUARIO}\" -g \"${GRUPO}\" -m 0600 \"${BASE_CANDIDATA}\" \"${BASE_ACTUAL}\"", StringComparison.Ordinal);
        Assert.True(idxCrearDir >= 0 && idxInstalarBase > idxCrearDir, "DIR_DATOS debe crearse antes de instalar la base.");
        Assert.Contains("/etc/papeleriapos-central/litestream.env", restaurar);
        Assert.Contains("litestream.service", restaurar);

        var actualizar = Leer("actualizar-central.sh");
        Assert.Contains("litestream.service", actualizar);
        Assert.Contains("curl_opts+=(-k)", actualizar);

        var vigilar = Leer("vigilar-central.sh");
        Assert.Contains("${HEALTHCHECKS_URL%/}/fail", vigilar);
        Assert.Contains("CURL_SALUD_OPTS+=(-k)", vigilar);
        Assert.Contains("/opt/papeleriapos-central-scripts/vigilar-central.sh", vigilar);
    }

    [Fact]
    public void En_linux_los_guiones_pasan_bash_n_validan_ip_leen_env_y_arman_ca_efimera_y_pfx()
    {
        if (!OperatingSystem.IsLinux())
            return;

        using var tmp = new CarpetaDePrueba();

        // 1. bash -n en todos los guiones del central.
        var archivos = Directory.GetFiles(CarpetaCentral, "*.sh")
            .Append(Path.Combine(CarpetaCentral, "papeleria-central-ctl"));
        foreach (var archivo in archivos)
        {
            var (codigo, _, error) = Correr("bash", ["-n", archivo]);
            Assert.True(codigo == 0, $"bash -n falló en {Path.GetFileName(archivo)}: {error}");
        }

        // 2. Validación de IP y reemplazo literal desde instalar-central.sh.
        var instalar = Path.Combine(CarpetaCentral, "instalar-central.sh");
        var scriptIp = $$"""
            set -euo pipefail
            eval "$(sed -n '/^es_ipv4_valida()/,/^}/p' '{{instalar}}')"
            eval "$(sed -n '/^validar_ip()/,/^}/p' '{{instalar}}')"
            validar_ip "100.64.0.10"
            validar_ip "fd00::10"
            ! validar_ip "100.64.0.10/24"
            ! validar_ip "100.64.0.10&id"
            ! validar_ip "central.local"
            ! validar_ip "999.1.1.1"
            """;
        var (codIp, _, errIp) = Correr("bash", ["-c", scriptIp]);
        Assert.True(codIp == 0, $"validar_ip falló: {errIp}");

        // 3. Parseo seguro de .env y url_salud() (con ';', comillas, CRLF, comentarios sangrados y solo https://).
        var envMixto = Path.Combine(tmp.Ruta, "mixto.env");
        File.WriteAllText(envMixto,
            "  # comentario sangrado\r\n\r\nCentral__Urls=\"http://192.0.2.10:5080;https://192.0.2.10:5443\"\r\n"
            + "HEALTHCHECKS_URL='https://hc-ping.com/00000000-0000-0000-0000-000000000000/'\r\n");
        var envSoloHttps = Path.Combine(tmp.Ruta, "https.env");
        File.WriteAllText(envSoloHttps, "Central__Urls=\"https://192.0.2.10:5443/\"\r\n");

        var actualizar = Path.Combine(CarpetaCentral, "actualizar-central.sh");
        var scriptEnv = $$"""
            set -euo pipefail
            eval "$(sed -n '/^leer_valor_env()/,/^}/p' '{{actualizar}}')"
            eval "$(sed -n '/^url_salud()/,/^}/p' '{{actualizar}}')"
            ARCHIVO_ENV='{{envMixto}}'
            test "$(url_salud)" = "http://192.0.2.10:5080/api/central/estado"
            hc="$(leer_valor_env '{{envMixto}}' 'HEALTHCHECKS_URL')"
            test "${hc%/}/fail" = "https://hc-ping.com/00000000-0000-0000-0000-000000000000/fail"
            ARCHIVO_ENV='{{envSoloHttps}}'
            test "$(url_salud)" = "https://192.0.2.10:5443/api/central/estado"
            """;
        var (codEnv, _, errEnv) = Correr("bash", ["-c", scriptEnv]);
        Assert.True(codEnv == 0, $"url_salud / leer_valor_env falló: {errEnv}");

        // 4. CA efímera + hoja .pfx verificada tanto por OpenSSL como por .NET X509Chain.
        var caCrt = Path.Combine(tmp.Ruta, "central-panel.crt");
        var pfx = Path.Combine(tmp.Ruta, "central-panel.pfx");
        var clave = "clave-prueba-pfx";
        var scriptTls = $$"""
            set -euo pipefail
            tmp_dir='{{tmp.Ruta}}/work'
            mkdir -p "${tmp_dir}"
            cat > "${tmp_dir}/ca.cnf" <<'EOF'
            [req]
            default_bits = 2048
            prompt = no
            default_md = sha256
            distinguished_name = dn
            x509_extensions = v3_ca
            [dn]
            CN = PapeleriaPos Central CA
            [v3_ca]
            subjectKeyIdentifier = hash
            authorityKeyIdentifier = keyid:always,issuer
            basicConstraints = critical, CA:TRUE, pathlen:0
            keyUsage = critical, keyCertSign, cRLSign
            EOF
            cat > "${tmp_dir}/leaf.cnf" <<'EOF'
            [req]
            default_bits = 2048
            prompt = no
            default_md = sha256
            distinguished_name = dn
            [dn]
            CN = PapeleriaPos Central
            EOF
            cat > "${tmp_dir}/leaf-ext.cnf" <<'EOF'
            [v3_leaf]
            subjectKeyIdentifier = hash
            authorityKeyIdentifier = keyid,issuer
            basicConstraints = critical, CA:FALSE
            keyUsage = critical, digitalSignature, keyEncipherment
            extendedKeyUsage = serverAuth
            subjectAltName = @alt
            [alt]
            IP.1 = 192.0.2.10
            EOF
            openssl genrsa -out "${tmp_dir}/ca.key" 2048 >/dev/null 2>&1
            openssl req -x509 -new -nodes -key "${tmp_dir}/ca.key" -sha256 -days 3650 \
              -out '{{caCrt}}' -config "${tmp_dir}/ca.cnf" -extensions v3_ca >/dev/null 2>&1
            openssl genrsa -out "${tmp_dir}/server.key" 2048 >/dev/null 2>&1
            openssl req -new -key "${tmp_dir}/server.key" -out "${tmp_dir}/server.csr" -config "${tmp_dir}/leaf.cnf" >/dev/null 2>&1
            openssl x509 -req -in "${tmp_dir}/server.csr" -CA '{{caCrt}}' -CAkey "${tmp_dir}/ca.key" -CAcreateserial \
              -out "${tmp_dir}/server.crt" -days 825 -sha256 -extfile "${tmp_dir}/leaf-ext.cnf" -extensions v3_leaf >/dev/null 2>&1
            rm -f "${tmp_dir}/ca.key" "${tmp_dir}/ca.srl"
            openssl verify -CAfile '{{caCrt}}' "${tmp_dir}/server.crt" >/dev/null
            openssl pkcs12 -export -out '{{pfx}}' -inkey "${tmp_dir}/server.key" -in "${tmp_dir}/server.crt" -passout 'pass:{{clave}}'
            """;
        var (codTls, _, errTls) = Correr("bash", ["-c", scriptTls]);
        Assert.True(codTls == 0, $"Generación TLS efímera falló: {errTls}");

        using var raiz = X509CertificateLoader.LoadCertificateFromFile(caCrt);
        using var hoja = X509CertificateLoader.LoadPkcs12FromFile(pfx, clave);

        var bcRaiz = Assert.Single(raiz.Extensions.OfType<X509BasicConstraintsExtension>());
        Assert.True(bcRaiz.CertificateAuthority);
        Assert.True(bcRaiz.HasPathLengthConstraint);
        Assert.Equal(0, bcRaiz.PathLengthConstraint);

        var bcHoja = Assert.Single(hoja.Extensions.OfType<X509BasicConstraintsExtension>());
        Assert.False(bcHoja.CertificateAuthority);
        Assert.True(hoja.HasPrivateKey);

        var san = Assert.Single(hoja.Extensions.OfType<X509SubjectAlternativeNameExtension>());
        Assert.Contains(IPAddress.Parse("192.0.2.10"), san.EnumerateIPAddresses());

        using var cadena = new X509Chain();
        cadena.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        cadena.ChainPolicy.CustomTrustStore.Add(raiz);
        cadena.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        Assert.True(cadena.Build(hoja), string.Join("; ", cadena.ChainStatus.Select(s => s.StatusInformation)));
    }

    private static (int Codigo, string Salida, string Error) Correr(string archivo, IEnumerable<string> argumentos)
    {
        using var proceso = new Process
        {
            StartInfo = new ProcessStartInfo(archivo)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            },
        };
        foreach (var argumento in argumentos)
            proceso.StartInfo.ArgumentList.Add(argumento);
        proceso.Start();
        var salida = proceso.StandardOutput.ReadToEnd();
        var error = proceso.StandardError.ReadToEnd();
        proceso.WaitForExit();
        return (proceso.ExitCode, salida, error);
    }
}
