#if !NETSTANDARD2_0
namespace SectigoCertificateManager.Utilities;

using System.Security.Cryptography;
#if NET472
using System;
using System.Formats.Asn1;
#endif

/// <summary>Writes keys as PKCS#8 and SubjectPublicKeyInfo on every supported framework.</summary>
internal static class Pkcs8Encoder {
#if !NET472
    public static byte[] Export(RSA key) => key.ExportPkcs8PrivateKey();

    public static byte[] Export(ECDsa key) => key.ExportPkcs8PrivateKey();

    public static byte[] ExportPublic(RSA key) => key.ExportSubjectPublicKeyInfo();

    public static byte[] ExportPublic(ECDsa key) => key.ExportSubjectPublicKeyInfo();
#else
    // .NET Framework has no PKCS#8 export, so the structures from RFC 5208, RFC 5915 and RFC 5280 are written here.
    private const string RsaEncryption = "1.2.840.113549.1.1.1";
    private const string EcPublicKey = "1.2.840.10045.2.1";

    public static byte[] Export(RSA key) {
        RSAParameters rsa = key.ExportParameters(includePrivateParameters: true);
        try {
            var inner = new AsnWriter(AsnEncodingRules.DER);
            using (inner.PushSequence()) {
                inner.WriteInteger(0);
                foreach (byte[]? part in new[] { rsa.Modulus, rsa.Exponent, rsa.D, rsa.P, rsa.Q, rsa.DP, rsa.DQ, rsa.InverseQ }) {
                    WriteUnsigned(inner, part!);
                }
            }

            return Wrap(inner, writer => WriteRsaAlgorithm(writer));
        } finally {
            Clear(rsa.D, rsa.P, rsa.Q, rsa.DP, rsa.DQ, rsa.InverseQ);
        }
    }

    public static byte[] Export(ECDsa key) {
        ECParameters ec = key.ExportParameters(includePrivateParameters: true);
        try {
            var inner = new AsnWriter(AsnEncodingRules.DER);
            using (inner.PushSequence()) {
                inner.WriteInteger(1);
                inner.WriteOctetString(ec.D);
                using (inner.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 1))) {
                    inner.WriteBitString(Point(ec));
                }
            }

            return Wrap(inner, writer => WriteEcAlgorithm(writer, key.KeySize));
        } finally {
            Clear(ec.D);
        }
    }

    public static byte[] ExportPublic(RSA key) {
        RSAParameters rsa = key.ExportParameters(includePrivateParameters: false);
        var inner = new AsnWriter(AsnEncodingRules.DER);
        using (inner.PushSequence()) {
            WriteUnsigned(inner, rsa.Modulus!);
            WriteUnsigned(inner, rsa.Exponent!);
        }

        return WrapPublic(inner.Encode(), writer => WriteRsaAlgorithm(writer));
    }

    public static byte[] ExportPublic(ECDsa key) =>
        WrapPublic(Point(key.ExportParameters(includePrivateParameters: false)), writer => WriteEcAlgorithm(writer, key.KeySize));

    private static byte[] Wrap(AsnWriter inner, Action<AsnWriter> writeAlgorithm) {
        byte[] encoded = inner.Encode();
        try {
            var outer = new AsnWriter(AsnEncodingRules.DER);
            using (outer.PushSequence()) {
                outer.WriteInteger(0);
                writeAlgorithm(outer);
                outer.WriteOctetString(encoded);
            }

            return outer.Encode();
        } finally {
            Clear(encoded);
        }
    }

    private static byte[] WrapPublic(byte[] key, Action<AsnWriter> writeAlgorithm) {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence()) {
            writeAlgorithm(writer);
            writer.WriteBitString(key);
        }

        return writer.Encode();
    }

    private static void WriteRsaAlgorithm(AsnWriter writer) {
        using (writer.PushSequence()) {
            writer.WriteObjectIdentifier(RsaEncryption);
            writer.WriteNull();
        }
    }

    private static void WriteEcAlgorithm(AsnWriter writer, int keySize) {
        using (writer.PushSequence()) {
            writer.WriteObjectIdentifier(EcPublicKey);
            writer.WriteObjectIdentifier(keySize switch {
                256 => "1.2.840.10045.3.1.7",
                384 => "1.3.132.0.34",
                521 => "1.3.132.0.35",
                _ => throw new NotSupportedException($"Unsupported curve size: {keySize}")
            });
        }
    }

    private static byte[] Point(ECParameters ec) {
        byte[] x = ec.Q.X!;
        byte[] y = ec.Q.Y!;
        var point = new byte[1 + x.Length + y.Length];
        point[0] = 4;
        Buffer.BlockCopy(x, 0, point, 1, x.Length);
        Buffer.BlockCopy(y, 0, point, 1 + x.Length, y.Length);
        return point;
    }

    private static void WriteUnsigned(AsnWriter writer, byte[] value) {
        int start = 0;
        while (start < value.Length - 1 && value[start] == 0) {
            start++;
        }

        writer.WriteIntegerUnsigned(value.AsSpan(start));
    }

    private static void Clear(params byte[]?[] secrets) {
        foreach (byte[]? secret in secrets) {
            if (secret is not null) {
                Array.Clear(secret, 0, secret.Length);
            }
        }
    }
#endif
}
#endif
