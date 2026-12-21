namespace Unity;

/// <summary>
/// Gives its <see cref="Tonemapping"/> a curve that vignettes, grades and tonemaps as HDRP does. It's made here, as a
/// material made at runtime can't be found by name when a scene reopens.
/// </summary>
[Title( "Unity Tonemap" ), Category( "Unity" )]
public sealed class UnityTonemap : Component, Component.ExecuteInEditor
{
	/// <summary>The curve applied after grading.</summary>
	[Property] public Tonemap Mode { get; set; } = Tonemap.Neutral;

	/// <summary>The grading, from <see cref="Grading.Lookup"/>. Null grades nothing.</summary>
	[Property] public Texture Grading { get; set; }

	/// <summary>A high definition vignette's intensity, smoothness and roundness, and 1 where it's round on screen. Zero intensity is none.</summary>
	[Property] public Vector4 Vignette { get; set; }

	[Property] public Vector2 VignetteCenter { get; set; } = new( 0.5f, 0.5f );

	[Property] public Color VignetteColor { get; set; } = Color.Black;

	protected override void OnEnabled()
	{
		if ( !Components.TryGet<Tonemapping>( out var tonemapping ) ) return;
		var curve = Material.Create( $"materials/unity/tonemap {Id}.vmat", "shaders/unity/tonemap.shader" );
		curve.Set( "g_nTonemap", (int)Mode );
		curve.Set( "g_bGraded", Grading is not null );
		if ( Grading is not null ) curve.Set( "g_tGrading", Grading );
		// As the pipeline hands its vignette to the shader: intensity times 3, smoothness times 5, and roundness from 6 down to 1.
		curve.Set( "g_vVignette", new Vector4( Vignette.x * 3, Vignette.y * 5, (1 - Vignette.z) * 6 + Vignette.z, Vignette.w ) );
		curve.Set( "g_vVignetteCenter", VignetteCenter );
		curve.Set( "g_vVignetteColor", new Vector4( VignetteColor.r, VignetteColor.g, VignetteColor.b, VignetteColor.a ) );
		tonemapping.CurveMaterial = curve;
	}
}

/// <summary>The high definition pipeline's tonemapping modes that the mount reproduces.</summary>
public enum Tonemap
{
	None,
	/// <summary>Unity's neutral curve: Hable's shape with its own constants, white at 5.3.</summary>
	Neutral
}
