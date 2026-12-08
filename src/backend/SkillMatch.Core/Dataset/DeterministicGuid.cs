using System.Security.Cryptography;
using System.Text;

namespace SkillMatch.Core.Dataset;

/// <summary>
/// Name-based deterministic UUIDs (RFC 9562 version 8 layout, SHA-256 based): the first 16 bytes of
/// SHA-256(UTF-8 "namespace:name") with the version and variant bits set. Stable across runs and machines.
/// </summary>
public static class DeterministicGuid
{
    public static Guid Create(string @namespace, string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(@namespace);
        ArgumentException.ThrowIfNullOrEmpty(name);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{@namespace}:{name}"));
        var bytes = hash.AsSpan(0, 16).ToArray();
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}
