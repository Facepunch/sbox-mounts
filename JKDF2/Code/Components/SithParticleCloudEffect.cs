using System;
using System.Collections.Generic;

namespace SithEngine;

/// <summary>
/// Shared JKDF2 rdParticle / sithParticle helper providing a crisp 4x4 point-filtered
/// square sprite matching JKDF2's untextured RD_GEOMODE_SOLIDCOLOR particle billboards,
/// plus retail 00gsmoke.mat / dusty.mat color ramps.
/// </summary>
public static class SithParticleAssets
{
	private static Sprite _squareSprite;

	// Retail 3do/mat/00gsmoke.mat 4-cel palette (Res2.gob + 01narsh.cmp).
	public static readonly Color[] GSmokeColors =
	[
		new( 155f / 255f, 155f / 255f, 155f / 255f ),
		new( 123f / 255f, 123f / 255f, 123f / 255f ),
		new( 87f / 255f, 87f / 255f, 87f / 255f ),
		new( 55f / 255f, 55f / 255f, 55f / 255f ),
	];

	// Retail mat/dusty.mat + warm highlight for punch impact sparks.
	public static readonly Color[] PunchSparkColors =
	[
		new( 1.0f, 0.96f, 0.86f ),
		new( 219f / 255f, 219f / 255f, 219f / 255f ),
		new( 187f / 255f, 187f / 255f, 187f / 255f ),
		new( 155f / 255f, 155f / 255f, 155f / 255f ),
	];

	public static Sprite GetOrCreateSquareSprite()
	{
		if ( _squareSprite is not null )
			return _squareSprite;

		const int size = 4;
		var pixels = new byte[size * size * 4];
		for ( int i = 0; i < pixels.Length; i++ )
			pixels[i] = 255;

		var tex = Texture.Create( size, size, ImageFormat.RGBA8888 )
			.WithName( "sith_particle_square" )
			.WithData( pixels )
			.WithStaticUsage()
			.Finish();

		var sprite = new Sprite();
		sprite.Animations.Clear();
		sprite.Animations.Add( new Sprite.Animation
		{
			Name = "default",
			FrameRate = 0f,
			LoopMode = Sprite.LoopMode.None,
			Origin = new Vector2( 0.5f, 0.5f ),
			Frames = new List<Sprite.Frame> { new() { Texture = tex } }
		} );

		return _squareSprite = sprite;
	}
}

/// <summary>
/// Auto-destroys a detached trail GameObject after its remaining particles fade out.
/// </summary>
[Hide]
public sealed class SithDetachedTrailCleanup : Component
{
	[Property] public float Lifetime { get; set; } = 1.2f;
	private float _age;

	protected override void OnUpdate()
	{
		_age += Time.Delta;
		if ( _age >= Lifetime )
			GameObject.Destroy();
	}
}
