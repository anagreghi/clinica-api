using System.Buffers.Binary;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ClinicaApi.Tests;

/// <summary>
/// Autenticador WebAuthn feito à mão para os testes: chave ECDSA P-256 (ES256), atestado "none", authenticatorData e
/// clientDataJSON montados byte a byte, como um celular ou chave de segurança faria.
/// </summary>
public sealed class AutenticadorDeSoftware(string origem = ApiFactory.Origem) : IDisposable
{
    private const byte Presenca = 0x01, Verificacao = 0x04, ComCredencial = 0x40;

    private readonly ECDsa _chave = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private byte[]? _idDoUsuario;
    private uint _contador;

    public byte[] IdDaCredencial { get; } = RandomNumberGenerator.GetBytes(32);

    /// <summary>Endereço que o "navegador" informa no clientDataJSON.</summary>
    public string Origem { get; set; } = origem;

    /// <summary>Falso simula um autenticador que não confirmou quem está usando (sem biometria nem PIN).</summary>
    public bool VerificaUsuario { get; set; } = true;

    /// <summary>Responde a <c>navigator.credentials.create()</c>.</summary>
    public string Criar(string opcoesJson)
    {
        using var opcoes = JsonDocument.Parse(opcoesJson);
        var raiz = opcoes.RootElement;
        _idDoUsuario = B64.Ler(raiz.GetProperty("user").GetProperty("id").GetString()!);
        var rpId = raiz.GetProperty("rp").GetProperty("id").GetString()!;
        var clientData = ClientData("webauthn.create", raiz.GetProperty("challenge").GetString()!);

        var parametros = _chave.ExportParameters(false);
        var cose = new CborWriter(CborConformanceMode.Ctap2Canonical);
        cose.WriteStartMap(5);
        cose.WriteInt32(1); cose.WriteInt32(2);   // kty: EC2
        cose.WriteInt32(3); cose.WriteInt32(-7);  // alg: ES256
        cose.WriteInt32(-1); cose.WriteInt32(1);  // crv: P-256
        cose.WriteInt32(-2); cose.WriteByteString(parametros.Q.X!);
        cose.WriteInt32(-3); cose.WriteByteString(parametros.Q.Y!);
        cose.WriteEndMap();

        var dadosDaCredencial = new List<byte>();
        dadosDaCredencial.AddRange(new byte[16]); // AAGUID
        dadosDaCredencial.AddRange(BigEndian((ushort)IdDaCredencial.Length));
        dadosDaCredencial.AddRange(IdDaCredencial);
        dadosDaCredencial.AddRange(cose.Encode());
        var authData = AuthData(rpId, ComCredencial, dadosDaCredencial.ToArray());

        var atestado = new CborWriter(CborConformanceMode.Ctap2Canonical);
        atestado.WriteStartMap(3);
        atestado.WriteTextString("fmt"); atestado.WriteTextString("none");
        atestado.WriteTextString("attStmt"); atestado.WriteStartMap(0); atestado.WriteEndMap();
        atestado.WriteTextString("authData"); atestado.WriteByteString(authData);
        atestado.WriteEndMap();

        return JsonSerializer.Serialize(new
        {
            id = B64.Escrever(IdDaCredencial),
            rawId = B64.Escrever(IdDaCredencial),
            type = "public-key",
            response = new
            {
                attestationObject = B64.Escrever(atestado.Encode()),
                clientDataJSON = B64.Escrever(clientData),
                transports = new[] { "internal" },
            },
            clientExtensionResults = new { },
        });
    }

    /// <summary>Responde a <c>navigator.credentials.get()</c>, assinando o desafio com a chave privada.</summary>
    public string Usar(string opcoesJson, string? rpId = null)
    {
        using var opcoes = JsonDocument.Parse(opcoesJson);
        var raiz = opcoes.RootElement;
        rpId ??= raiz.GetProperty("rpId").GetString()!;
        var clientData = ClientData("webauthn.get", raiz.GetProperty("challenge").GetString()!);
        _contador++;
        var authData = AuthData(rpId, 0, []);
        var assinatura = _chave.SignData([.. authData, .. SHA256.HashData(clientData)], HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence);

        return JsonSerializer.Serialize(new
        {
            id = B64.Escrever(IdDaCredencial),
            rawId = B64.Escrever(IdDaCredencial),
            type = "public-key",
            response = new
            {
                authenticatorData = B64.Escrever(authData),
                clientDataJSON = B64.Escrever(clientData),
                signature = B64.Escrever(assinatura),
                userHandle = _idDoUsuario is null ? null : B64.Escrever(_idDoUsuario),
            },
            clientExtensionResults = new { },
        });
    }

    private byte[] ClientData(string tipo, string desafio) => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
    {
        type = tipo,
        challenge = desafio,
        origin = Origem,
        crossOrigin = false,
    }));

    private byte[] AuthData(string rpId, byte flagsExtras, byte[] resto)
    {
        var flags = (byte)(Presenca | (VerificaUsuario ? Verificacao : 0) | flagsExtras);
        return [.. SHA256.HashData(Encoding.UTF8.GetBytes(rpId)), flags, .. BigEndian(_contador), .. resto];
    }

    private static byte[] BigEndian(uint valor)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, valor);
        return bytes;
    }

    private static byte[] BigEndian(ushort valor)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, valor);
        return bytes;
    }

    public void Dispose() => _chave.Dispose();
}

internal static class B64
{
    public static string Escrever(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Ler(string texto)
    {
        var b64 = texto.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '='));
    }
}
