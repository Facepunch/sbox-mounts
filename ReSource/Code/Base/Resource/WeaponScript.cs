namespace Respawn;

/// <summary>Exposes converted weapon info without requiring a model to be loaded first.</summary>
internal sealed class WeaponScriptLoader( SourceModelWeaponData data ) : ResourceLoader<RespawnGameMount>
{
	protected override object Load() => System.Text.Json.JsonSerializer.Serialize( data );
}
