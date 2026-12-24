// Copyright (c) Bruno Sales <me@baliestri.dev>. Licensed under the zlib/libpng License.
// See the LICENSE file in the repository root for full license text.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using PinentryForWindows.Cli.Terminal;
using PinentryForWindows.Contracts.Errors;
using PinentryForWindows.Contracts.Protocols;

namespace PinentryForWindows.Windows.Broker;

/// <summary>
///   The paired clients in <c>clients/</c>: <c>&lt;fingerprint&gt;.cer</c>, <c>.origin</c> and an optional
///   <c>.grants</c> with one protocol per line. Pinentry needs no grant; every other protocol needs its own.
/// </summary>
internal sealed class ClientRegistry(string clientsDirectory) {
  public const string GRANTS_EXTENSION = ".grants";
  private const int MIN_PREFIX = 8;

  private readonly static (string Extension, string Protocol)[] _legacyApprovals = [
    (".agent-extra", KnownProtocols.GPG_AGENT_EXTRA),
    (".ssh-agent", KnownProtocols.SSH_AGENT)
  ];

  public IReadOnlyList<PairedClient> List() {
    if (!Directory.Exists(clientsDirectory)) {
      return [];
    }

    var clients = new List<PairedClient>();
    foreach (var originPath in Directory.EnumerateFiles(clientsDirectory, "*.origin")) {
      var fingerprint = Path.GetFileNameWithoutExtension(originPath);
      if (!IsFingerprint(fingerprint)) {
        continue;
      }

      try {
        using var certificate =
          X509CertificateLoader.LoadCertificateFromFile(Path.ChangeExtension(originPath, ".cer"));
        clients.Add(new PairedClient(fingerprint, File.ReadAllText(originPath, Encoding.UTF8),
          certificate.NotAfter.ToUniversalTime(), ReadGrants(fingerprint)));
      }
      catch (Exception error) when (error is IOException or CryptographicException) {
        /* Ignore a concurrently removed or damaged pairing. */
      }
    }

    return clients.OrderBy(static client => client.Origin, StringComparer.Ordinal)
      .ThenBy(static client => client.Fingerprint, StringComparer.Ordinal).ToArray();
  }

  /// <summary>Finds a pairing by certificate file, exact origin (<c>wsl:name</c>) or fingerprint prefix.</summary>
  public PairedClient Resolve(string selector) {
    var clients = List();
    if (File.Exists(selector) ||
        selector.EndsWith(".cer", StringComparison.OrdinalIgnoreCase) ||
        selector.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
        selector.Contains(Path.AltDirectorySeparatorChar, StringComparison.Ordinal)) {
      using var certificate = CertificateFile.Load(selector);
      var fingerprint = BrokerIdentity.Fingerprint(certificate);
      return clients.FirstOrDefault(client => string.Equals(client.Fingerprint, fingerprint, StringComparison.Ordinal))
             ?? throw new CodedException(ErrorCode.ClientNotPaired);
    }

    PairedClient[] matches;
    if (selector.StartsWith("wsl:", StringComparison.Ordinal)) {
      matches = clients.Where(client => string.Equals(client.Origin, selector, StringComparison.Ordinal)).ToArray();
    }
    else if (selector.Length is >= MIN_PREFIX and <= 64 &&
             selector.All(Uri.IsHexDigit)) {
      matches = clients.Where(client =>
        client.Fingerprint.StartsWith(selector, StringComparison.OrdinalIgnoreCase)).ToArray();
    }
    else {
      throw new CodedException(ErrorCode.InvalidValue,
        "a client is a certificate file, an origin such as wsl:archlinux, or at least 8 digits of its fingerprint");
    }

    return matches switch {
      [var single] => single,
      [] => throw new CodedException(ErrorCode.ClientNotFound),
      var _ => throw new CodedException(ErrorCode.ClientSelectorAmbiguous)
    };
  }

  /// <summary>Deletes the pairing, its grants and any legacy approval. Cached passphrases are not touched.</summary>
  public void Remove(PairedClient client)
    => RemoveFiles(client.Fingerprint);

  /// <summary>Deletes every pairing, including those whose certificate can no longer be read.</summary>
  public void RemoveAll() {
    if (!Directory.Exists(clientsDirectory)) {
      return;
    }

    foreach (var originPath in Directory.EnumerateFiles(clientsDirectory, "*.origin").ToArray()) {
      var fingerprint = Path.GetFileNameWithoutExtension(originPath);
      if (IsFingerprint(fingerprint)) {
        RemoveFiles(fingerprint);
      }
    }
  }

  public void Grant(PairedClient client, string alpn) {
    CheckGrantable(alpn);
    var grants = ReadGrants(client.Fingerprint).ToList();
    if (grants.Contains(alpn, StringComparer.Ordinal)) {
      return;
    }

    grants.Add(alpn);
    WriteGrants(client.Fingerprint, grants);
  }

  public void Revoke(PairedClient client, string alpn) {
    CheckGrantable(alpn);
    var grants = ReadGrants(client.Fingerprint).Where(grant => !string.Equals(grant, alpn, StringComparison.Ordinal))
      .ToList();
    WriteGrants(client.Fingerprint, grants);
  }

  public bool HasGrant(string fingerprint, string alpn)
    => IsFingerprint(fingerprint) && ReadGrants(fingerprint).Contains(alpn, StringComparer.Ordinal);

  /// <summary>
  ///   The protocols of this client that <see cref="MigrateLegacyApprovals()" /> would turn into grants. Changes nothing.
  /// </summary>
  public IReadOnlyList<string> PendingLegacyApprovals(PairedClient client)
    => _legacyApprovals.Where(approval => File.Exists(PathFor(client.Fingerprint, approval.Extension)))
      .Select(static approval => approval.Protocol).Except(client.Grants, StringComparer.Ordinal).ToArray();

  /// <summary>Turns the per-kind approval files of releases before 3.0.0 into grants. Safe to run again.</summary>
  public int MigrateLegacyApprovals() {
    if (!Directory.Exists(clientsDirectory)) {
      return 0;
    }

    return _legacyApprovals.Sum(approval => MigrateLegacyApprovals(approval.Extension, approval.Protocol));
  }

  private int MigrateLegacyApprovals(string extension, string protocol) {
    var migrated = 0;
    foreach (var approvalPath in Directory.EnumerateFiles(clientsDirectory, "*" + extension).ToArray()) {
      var fingerprint = Path.GetFileNameWithoutExtension(approvalPath);
      if (!IsFingerprint(fingerprint)) {
        continue;
      }

      var grants = ReadGrants(fingerprint).ToList();
      if (!grants.Contains(protocol, StringComparer.Ordinal)) {
        grants.Add(protocol);
        WriteGrants(fingerprint, grants);
      }

      File.Delete(approvalPath);
      migrated++;
    }

    return migrated;
  }

  private static void CheckGrantable(string alpn) {
    if (!KnownProtocols.IsWellFormed(alpn)) {
      throw new CodedException(ErrorCode.InvalidValue, "a protocol looks like pfw-ssh-agent/1");
    }

    if (string.Equals(alpn, KnownProtocols.PINENTRY, StringComparison.Ordinal)) {
      throw new CodedException(ErrorCode.InvalidValue, "every paired client may use pinentry without a grant");
    }
  }

  private static bool IsFingerprint(string value)
    => value.Length == 64 && value.All(Uri.IsHexDigit);

  private void RemoveFiles(string fingerprint) {
    foreach (var extension in new[] { GRANTS_EXTENSION, ".origin", ".cer" }
               .Concat(_legacyApprovals.Select(static approval => approval.Extension))) {
      var path = PathFor(fingerprint, extension);
      if (File.Exists(path)) {
        File.Delete(path);
      }
    }
  }

  private string PathFor(string fingerprint, string extension)
    => Path.Combine(clientsDirectory, fingerprint + extension);

  private IReadOnlyList<string> ReadGrants(string fingerprint) {
    var path = PathFor(fingerprint, GRANTS_EXTENSION);
    if (!File.Exists(path)) {
      return [];
    }

    return File.ReadAllLines(path, Encoding.UTF8).Select(static line => line.Trim())
      .Where(KnownProtocols.IsWellFormed).Distinct(StringComparer.Ordinal).ToArray();
  }

  private void WriteGrants(string fingerprint, IReadOnlyCollection<string> grants) {
    var path = PathFor(fingerprint, GRANTS_EXTENSION);
    if (grants.Count == 0) {
      if (File.Exists(path)) {
        File.Delete(path);
      }

      return;
    }

    File.WriteAllText(path, string.Concat(grants.Select(static grant => grant + "\n")), Encoding.UTF8);
  }
}
