namespace Unity;

/// <summary>A camera's volumetric fog settings. Otherwise lights glow only when looked at, and fog ends at 4096 units.</summary>
[Title( "Volumetric Fog Settings" ), Category( "Unity" )]
public sealed class VolumetricFogSettings : BasePostProcess<VolumetricFogSettings>
{
	/// <summary>How much light scatters forwards, from -1 (all back) through 0 (evenly) to 1 (all forwards).</summary>
	[Property, Range( -1, 1 )] public float Anisotropy { get; set; }

	/// <summary>How far volumetric fog is worked out to, in units.</summary>
	[Property] public float DrawDistance { get; set; } = 4096;

	public override bool IsCameraEffect => true;

	public override void Render()
	{
		var fog = TargetCamera.VolumetricFog;
		fog.Anisotropy = GetWeighted( x => x.Anisotropy, 1f );
		fog.DrawDistance = GetWeighted( x => x.DrawDistance, 4096f );
	}
}
