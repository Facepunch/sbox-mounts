namespace Source1;

/// <summary>
/// Serialized metadata for a Titanfall 2 authored zipline span (<c>Zipline=1</c>).
/// </summary>
[Hide]
public sealed class RespawnZipline : Component
{
	[Property] public Vector3 Start { get; set; }
	[Property] public Vector3 End { get; set; }
	[Property] public float AutoDetachDistance { get; set; } = 150f;
}
