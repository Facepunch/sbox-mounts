using System;
using Sandbox.Rendering;

namespace SithEngine;

/// <summary>
/// Client-side underwater view. While the scene camera sits inside a water sector it applies the sector's
/// JKDF2 TINT (stdPalEffects palette maths) and the engine's underwater aspect wobble (sithRender.c).
/// JKDF2 has no underwater blur, warp or audio filter, so none is added here.
/// </summary>
[Title( "Sith Underwater View" )]
[Category( "Sith Engine" )]
[Icon( "scuba_diving" )]
[Library( "sith_underwater_view" )]
public sealed class SithUnderwaterView : BasePostProcess<SithUnderwaterView>
{
	[ConVar( "sith_underwater_wobble" )]
	public static bool WobbleEnabled { get; set; } = true;

	private static Material _material;
	private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CameraComponent, RenderAttributes> _cameraAttributes = new();

	/// <summary>True while the local camera is inside a water sector.</summary>
	public static bool CameraUnderwater { get; private set; }

	/// <summary>
	/// JKDF2 tint: each channel is scaled by 1 + own tint - half the sum of the other two, so m10's
	/// (0.4, 0.8, 1.0) becomes R x0.5, G x1.1, B x1.4.
	/// </summary>
	public static Vector3 TintToScale( Vector3 tint )
	{
		float r = Math.Clamp( tint.x, 0f, 1f );
		float g = Math.Clamp( tint.y, 0f, 1f );
		float b = Math.Clamp( tint.z, 0f, 1f );
		return new Vector3(
			MathF.Max( 0f, 1f + r - 0.5f * (g + b) ),
			MathF.Max( 0f, 1f + g - 0.5f * (r + b) ),
			MathF.Max( 0f, 1f + b - 0.5f * (r + g) ) );
	}

	/// <summary>Underwater FOV wobble in degrees: sin( t * 70 deg ), +-1 degree.</summary>
	public static float FovWobbleDegrees => WobbleEnabled ? MathF.Sin( Time.Now * 70f * MathF.PI / 180f ) : 0f;

	/// <summary>
	/// Where the camera really renders from. Camera modifiers (the JK third-person rig) move the composed view
	/// away from the camera object's own transform, so the water test has to use the composed view.
	/// </summary>
	public static Vector3 ViewPosition( CameraComponent camera )
	{
		return camera.Scene is { IsEditor: false } ? camera.View.Position : camera.WorldPosition;
	}

	protected override void OnUpdate()
	{
		var camera = Scene.Camera;
		CameraUnderwater = !Scene.IsEditor && camera.IsValid() && SithWaterVolume.Find( Scene, ViewPosition( camera ) ) is not null;
	}

	protected override void OnDisabled() => CameraUnderwater = false;

	public override void Render()
	{
		var volume = SithWaterVolume.Find( Scene, ViewPosition( Camera ) );
		if ( volume is null )
			return;

		_material ??= Material.FromShader( "shaders/sith_underwater.shader" );
		if ( !_material.IsValid() )
			return;

		float wobble = WobbleEnabled && !Scene.IsEditor ? MathF.Sin( Time.Now * 100f * MathF.PI / 180f ) / 60f : 0f;

		// The shared Attributes bag is cleared every time another camera builds this effect, which would wipe
		// the values before this camera's blit runs, so each camera keeps its own.
		var attributes = _cameraAttributes.GetValue( Camera, _ => new RenderAttributes() );
		attributes.Set( "SithTintScale", TintToScale( volume.Tint ) );
		attributes.Set( "SithAspectWobble", wobble );

		var blit = BlitMode.WithBackbuffer( _material, Stage.AfterPostProcess, 500 );
		blit.Attributes = attributes;
		Blit( blit, "SithUnderwater" );
	}
}
