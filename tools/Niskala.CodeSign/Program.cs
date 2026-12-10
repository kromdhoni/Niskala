using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

const string subjectName = "CN=Niskala Code Signing, O=Niskala, C=ID";
const string pfxPassword = "NiskalaCodeSign2026!";
var outputPath = Path.Combine(Directory.GetCurrentDirectory(), "NiskalaCodeSign.pfx");

using var rsa = RSA.Create(2048);

var request = new CertificateRequest(
    subjectName,
    rsa,
    HashAlgorithmName.SHA256,
    RSASignaturePadding.Pkcs1);

// Code signing enhanced key usage (OID: 1.3.6.1.5.5.7.3.3)
var codeSigningOid = new Oid("1.3.6.1.5.5.7.3.3");
request.CertificateExtensions.Add(
    new X509EnhancedKeyUsageExtension(
        new OidCollection { codeSigningOid },
        critical: false));

// Basic constraints: CA=false (end entity)
request.CertificateExtensions.Add(
    new X509BasicConstraintsExtension(
        certificateAuthority: false,
        hasPathLengthConstraint: false,
        pathLengthConstraint: 0,
        critical: true));

// Key usage: digital signature, key encipherment
request.CertificateExtensions.Add(
    new X509KeyUsageExtension(
        X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
        critical: true));

// Subject key identifier
request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

var cert = request.CreateSelfSigned(
    DateTimeOffset.UtcNow.AddDays(-1),
    DateTimeOffset.UtcNow.AddYears(5));

// Export to PFX with private key
var pfxBytes = cert.Export(X509ContentType.Pfx, pfxPassword);
await File.WriteAllBytesAsync(outputPath, pfxBytes);

Console.WriteLine($"Self-signed code signing certificate created:");
Console.WriteLine($"  Path: {outputPath}");
Console.WriteLine($"  Subject: {subjectName}");
Console.WriteLine($"  Thumbprint: {cert.Thumbprint}");
Console.WriteLine($"  Expires: {cert.NotAfter}");
Console.WriteLine($"  PFX password: {pfxPassword}");
Console.WriteLine();
Console.WriteLine("To sign the installer:");
Console.WriteLine($"  signtool.exe sign /f \"{outputPath}\" /p \"{pfxPassword}\" /t http://timestamp.digicert.com \"<installer.msi>\"");
