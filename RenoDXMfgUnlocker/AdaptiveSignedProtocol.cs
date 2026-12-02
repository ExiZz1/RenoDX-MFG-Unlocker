using System.Buffers.Binary;
using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RenoDXMfgUnlocker;

internal enum AdaptiveKeyState { Active, Retiring, Revoked }
internal sealed record AdaptivePublicKey(string Id,string Spki,string Fingerprint,AdaptiveKeyState State);
internal sealed record AdaptiveTrustTransition(AdaptivePublicKey? AddKey,ImmutableArray<string> Retire,ImmutableArray<string> Revoke);
// All fields are required, including explicit null/empty values for the other message shapes.
internal sealed record SignedAdaptivePayload(string Protocol,int Schema,string Purpose,string Authority,string Issuer,string KeyId,
    string Id,long Revision,string Engine,ImmutableArray<string> Adapters,ImmutableArray<LocalIntegrationRule> Rules,
    ImmutableArray<RuleRevocation> Revocations,AdaptiveTrustTransition? Transition);
internal sealed class AdaptiveSignatureException(string reason):IOException(reason)
{internal string Reason=>Message;}

/// <summary>No production roots. Constructing this authority requires an explicit isolated test pin.</summary>
internal sealed class AdaptiveTestAuthority
{
    internal string Issuer {get;}
    internal AdaptivePublicKey Root {get;}
    internal string Identity {get;}
    private AdaptiveTestAuthority(string issuer,AdaptivePublicKey root){Issuer=issuer;Root=root;Identity=EvidencePolicy.Id(Encoding.UTF8.GetBytes(issuer+"\0"+root.Id+"\0"+root.Fingerprint));}
    internal static AdaptiveTestAuthority Pin(string issuer,AdaptivePublicKey root){
        if(!ValidatedDevelopmentRules.Identifier(issuer)||!issuer.StartsWith("test.",StringComparison.Ordinal)||root.State!=AdaptiveKeyState.Active)throw new AdaptiveSignatureException("TestAuthorityRequired");
        AdaptiveSignedProtocol.CheckKey(root);return new(issuer,root);
    }
}
internal sealed class VerifiedAdaptiveRules
{
    internal SignedAdaptivePayload Payload {get;}
    internal ImmutableArray<byte> Bytes {get;}
    internal string Identity {get;}
    internal string AuthorityIdentity {get;}
    internal bool ProductionAuthority=>false;
    private VerifiedAdaptiveRules(SignedAdaptivePayload payload,byte[] bytes,string authority){Payload=payload;Bytes=bytes.ToImmutableArray();Identity=EvidencePolicy.Id(bytes);AuthorityIdentity=authority;}
    internal static VerifiedAdaptiveRules Authenticate(ReadOnlySpan<byte> envelope,AdaptiveTestAuthority authority,IReadOnlyDictionary<string,AdaptivePublicKey> keys,bool historical=false)
    {
        try{
            var frozen=envelope.ToArray();var payloadBytes=AdaptiveSignedProtocol.Extract(frozen,out var signature);
            using var json=JsonDocument.Parse(payloadBytes,new JsonDocumentOptions{MaxDepth=16});
            ValidatedDevelopmentRules.CheckProperties(json.RootElement);
            // Only bounded routing data is inspected before authentication. No document effects occur here.
            var root=json.RootElement;var purpose=root.GetProperty("Purpose").GetString();var issuer=root.GetProperty("Issuer").GetString();var id=root.GetProperty("KeyId").GetString();
            if(issuer!=authority.Issuer)throw new AdaptiveSignatureException("UnsupportedIssuer");
            if(id is null||!keys.TryGetValue(id,out var key))throw new AdaptiveSignatureException("UnknownKey");
            if(key.State==AdaptiveKeyState.Revoked||key.State==AdaptiveKeyState.Retiring&&!historical)throw new AdaptiveSignatureException("SignerNotActive");
            if(purpose is not(AdaptiveSignedProtocol.PackPurpose or AdaptiveSignedProtocol.RevokePurpose or AdaptiveSignedProtocol.TransitionPurpose))throw new AdaptiveSignatureException("WrongPurpose");
            AdaptiveSignedProtocol.CheckKey(key);
            using(var rsa=RSA.Create()){
                var spki=Convert.FromBase64String(key.Spki);rsa.ImportSubjectPublicKeyInfo(spki,out var read);
                if(read!=spki.Length||!rsa.VerifyData(AdaptiveSignedProtocol.SigningBytes(purpose,payloadBytes),signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pss))throw new AdaptiveSignatureException("InvalidSignature");
            }
            var p=JsonSerializer.Deserialize<SignedAdaptivePayload>(payloadBytes,ValidatedDevelopmentRules.Options())??throw new AdaptiveSignatureException("MissingPayload");
            AdaptiveSignedProtocol.Validate(p);return new(p,frozen,authority.Identity);
        }catch(AdaptiveSignatureException){throw;}
        catch(Exception e)when(e is JsonException or InvalidDataException or FormatException or CryptographicException or KeyNotFoundException or InvalidOperationException or ArgumentException){throw new AdaptiveSignatureException("InvalidSignedDocument");}
    }
}
internal static class AdaptiveSignedProtocol
{
    internal const string Protocol="RenoDX.AdaptiveIntegrationRules";
    internal const string PackPurpose="integration-rules";
    internal const string RevokePurpose="integration-revocations";
    internal const string TransitionPurpose="integration-trust-transition";
    internal const int MaxPayload=128*1024;
    internal const int MaxEnvelope=MaxPayload+524;
    private static ReadOnlySpan<byte> Magic=>"RDXAIR01"u8;
    internal static byte[] SigningBytes(string purpose,ReadOnlySpan<byte> payload){
        if(purpose is not(PackPurpose or RevokePurpose or TransitionPurpose)||payload.Length>MaxPayload)throw new AdaptiveSignatureException("WrongPurposeOrSize");
        var domain=Encoding.UTF8.GetBytes("RenoDX\0AdaptiveIntegrationRules\0RSA-PSS-SHA256\0v1\0"+purpose+"\0");
        var bytes=new byte[domain.Length+4+payload.Length];domain.CopyTo(bytes,0);BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(domain.Length),checked((uint)payload.Length));payload.CopyTo(bytes.AsSpan(domain.Length+4));return bytes;
    }
    internal static byte[] Envelope(ReadOnlySpan<byte> payload,ReadOnlySpan<byte> signature){
        if(payload.Length is <2 or >MaxPayload||signature.Length is not(384 or 512))throw new AdaptiveSignatureException("EnvelopeSize");
        var bytes=new byte[12+payload.Length+signature.Length];Magic.CopyTo(bytes);BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8),checked((uint)payload.Length));payload.CopyTo(bytes.AsSpan(12));signature.CopyTo(bytes.AsSpan(12+payload.Length));return bytes;
    }
    internal static byte[] Extract(byte[] envelope,out byte[] signature){
        if(envelope.Length is <398 or >MaxEnvelope||!envelope.AsSpan(0,8).SequenceEqual(Magic))throw new AdaptiveSignatureException("EnvelopeFormat");
        var n=BinaryPrimitives.ReadUInt32BigEndian(envelope.AsSpan(8,4));
        if(n is <2 or >MaxPayload||envelope.Length-12-(long)n is not(384 or 512))throw new AdaptiveSignatureException("EnvelopeSize");
        signature=envelope.AsSpan(12+(int)n).ToArray();return envelope.AsSpan(12,(int)n).ToArray();
    }
    internal static byte[] Serialize(SignedAdaptivePayload payload)=>JsonSerializer.SerializeToUtf8Bytes(payload,ValidatedDevelopmentRules.Options());
    internal static void CheckKey(AdaptivePublicKey key){
        if(!ValidatedDevelopmentRules.Identifier(key.Id)||!Enum.IsDefined(key.State)||!EvidencePolicy.Hash(key.Fingerprint)||key.Spki is not{Length:>0 and <=2048})throw new AdaptiveSignatureException("InvalidPublicKey");
        var bytes=Convert.FromBase64String(key.Spki);using var rsa=RSA.Create();rsa.ImportSubjectPublicKeyInfo(bytes,out var read);
        if(read!=bytes.Length||rsa.KeySize is not(3072 or 4096)||EvidencePolicy.Id(bytes)!=key.Fingerprint)throw new AdaptiveSignatureException("InvalidPublicKey");
    }
    internal static void Validate(SignedAdaptivePayload p){
        if(p.Protocol!=Protocol||p.Schema!=1||p.Authority!="IsolatedTestAuthority"||p.Engine!="adaptive-shadow-v1"||!ValidatedDevelopmentRules.Identifier(p.Id)||!p.Id.StartsWith("test.",StringComparison.Ordinal)||p.Revision is <1 or >1000000000)throw new AdaptiveSignatureException("SchemaOrAuthority");
        if(p.Adapters.IsDefault||p.Adapters.Length>3||p.Adapters.Distinct().Count()!=p.Adapters.Length||p.Adapters.Any(a=>a is not("predicate-v1" or "boundary-v1" or "catalog-v1")))throw new AdaptiveSignatureException("UnsupportedAdapter");
        if(p.Purpose==PackPurpose){
            if(p.Transition is not null||p.Adapters.Length==0||p.Rules.IsDefaultOrEmpty||p.Rules.Any(r=>r is null||r.RequiredAdapters.IsDefault||r.RequiredAdapters.Any(a=>!p.Adapters.Contains(a))))throw new AdaptiveSignatureException("InvalidPackShape");
            ValidatedDevelopmentRules.ValidateContent(p.Rules,p.Revocations,p.Revision);
        }else if(p.Purpose==RevokePurpose){
            if(p.Transition is not null||p.Rules.IsDefault||p.Rules.Length!=0||p.Adapters.Length!=0||p.Revocations.IsDefaultOrEmpty||p.Revocations.Length>128||p.Revocations.Any(r=>r is null||r.Revision is <1 or >1000000000||!ValidatedDevelopmentRules.Identifier(r.Reason))||p.Revocations.Select(r=>r.Revision).Distinct().Count()!=p.Revocations.Length)throw new AdaptiveSignatureException("InvalidRevocation");
        }else if(p.Purpose==TransitionPurpose){
            var t=p.Transition;
            if(t is null||p.Rules.IsDefault||p.Rules.Length!=0||p.Revocations.IsDefault||p.Revocations.Length!=0||p.Adapters.Length!=0||t.Retire.IsDefault||t.Revoke.IsDefault||t.Retire.Length+t.Revoke.Length>16||t.Retire.Concat(t.Revoke).Any(k=>!ValidatedDevelopmentRules.Identifier(k))||t.Retire.Concat(t.Revoke).Distinct().Count()!=t.Retire.Length+t.Revoke.Length)throw new AdaptiveSignatureException("InvalidTransition");
            if(t.AddKey is not null){CheckKey(t.AddKey);if(t.AddKey.State!=AdaptiveKeyState.Active||t.Retire.Contains(t.AddKey.Id)||t.Revoke.Contains(t.AddKey.Id))throw new AdaptiveSignatureException("InvalidNewKey");}
        }else throw new AdaptiveSignatureException("WrongPurpose");
    }
}
