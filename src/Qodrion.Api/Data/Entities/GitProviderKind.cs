namespace Qodrion.Api.Data.Entities;

/// <summary>QODR-0151 — uzak Git repo taraması için desteklenen sağlayıcılar (v1: yalnızca bu üç SaaS hostname'i).</summary>
public enum GitProviderKind
{
    GitHub,
    Bitbucket,
    AzureDevOps,
    Generic,
}
