namespace Cdns.Domain.Entities.CusdecTables;

/// <summary>
/// Which Oracle source a container row came from. The two sources use incompatible
/// meanings for container_key (KEY_RNK vs INSTANCE_ID) and for status/pass-number,
/// so rows from different sources are kept apart and never merged.
/// </summary>
public static class CusDecContainerSources
{
    public const string Main = "main";
    public const string Dispatch = "dispatch";
}