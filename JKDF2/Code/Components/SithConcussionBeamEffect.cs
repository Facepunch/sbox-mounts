using System;
using System.Collections.Generic;

namespace SithEngine;

/// <summary>
/// Replicates JKDF2 Concussion Rifle secondary fire (+concblast2p / +concblast3p)
/// expanding perpendicular particle shockwave rings along the beam path and at the impact point.
/// </summary>
[Hide]
[Library( "sith_concussion_beam_effect" )]
public sealed class SithConcussionBeamEffect : Component
{
	[Property] public Vector3 Start { get; set; }
	[Property] public Vector3 End { get; set; }
	[Property] public bool HasHit { get; set; }
	[Property] public Vector3 HitNormal { get; set; }
	[Property] public float UnitScale { get; set; } = 400f;

	private static Sprite _dotSprite;

	// Retail mat/dusty.mat 5-cel palette (RGB from Res2.gob + dflt.cmp).
	private static readonly Color[] DustyColors =
	[
		new( 219f / 255f, 219f / 255f, 219f / 255f ),
		new( 203f / 255f, 203f / 255f, 203f / 255f ),
		new( 179f / 255f, 183f / 255f, 207f / 255f ),
		new( 187f / 255f, 187f / 255f, 187f / 255f ),
		new( 163f / 255f, 171f / 255f, 195f / 255f ),
	];

	// Retail mat/00ramp4.mat 5-cel palette (RGB from Res2.gob + dflt.cmp).
	private static readonly Color[] Ramp4Colors =
	[
		new( 223f / 255f, 231f / 255f, 255f / 255f ),
		new( 195f / 255f, 215f / 255f, 255f / 255f ),
		new( 163f / 255f, 195f / 255f, 255f / 255f ),
		new( 135f / 255f, 175f / 255f, 255f / 255f ),
		new( 0f, 0f, 1f ),
	];

	private ParticleEffect _effect;
	private float _age;

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Scene is null )
			return;

		var dotSprite = GetOrCreateDotSprite();
		if ( dotSprite is null )
			return;

		_effect = GameObject.AddComponent<ParticleEffect>();
		_effect.MaxParticles = 2048;
		_effect.ApplyShape = false;
		_effect.ApplyColor = false;
		_effect.ApplyAlpha = false;
		_effect.ApplyRotation = false;
		_effect.Force = false;
		_effect.Damping = 0f;

		var renderer = GameObject.AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = dotSprite;
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		renderer.Lighting = false;
		renderer.Shadows = false;
		renderer.Opaque = false;
		renderer.Additive = false;
		renderer.Scale = 1f;
		renderer.Alignment = ParticleSpriteRenderer.BillboardAlignment.LookAtCamera;

		float scale = UnitScale > 0f ? UnitScale : 400f;
		var delta = End - Start;
		float dist = delta.Length;

		if ( dist > 4f )
		{
			var dir = delta / dist;
			float step = 0.3f * scale;
			float first = MathF.Min( 0.15f * scale, dist * 0.5f );

			for ( float d = first; d < dist; d += step )
			{
				EmitRing(
					_effect,
					Start + dir * d,
					dir,
					scale,
					count: 64,
					minRadiusJku: 0.0012f,
					maxRadiusJku: 0.0015f,
					pitchRangeDeg: 5f,
					growthSpeed: 80f,
					dotSize: 0.0055f * scale,
					baseTimer: 0.12f,
					fadeSpan: 0.28f,
					DustyColors );
			}
		}

		if ( HasHit )
		{
			var impactAxis = HitNormal.LengthSquared > 1e-4f
				? HitNormal.Normal
				: (delta.LengthSquared > 1e-4f ? -delta.Normal : Vector3.Up);
			var impactCenter = End + impactAxis * 3f;

			EmitRing(
				_effect,
				impactCenter,
				impactAxis,
				scale,
				count: 64,
				minRadiusJku: 0.0015f,
				maxRadiusJku: 0.0020f,
				pitchRangeDeg: 8f,
				growthSpeed: 100f,
				dotSize: 0.0065f * scale,
				baseTimer: 0.14f,
				fadeSpan: 0.30f,
				Ramp4Colors );
		}
	}

	protected override void OnUpdate()
	{
		_age += Time.Delta;
		if ( _age >= 0.55f || (_age > 0.1f && (_effect is null || !_effect.IsValid() || _effect.Particles.Count == 0)) )
		{
			GameObject.Destroy();
		}
	}

	private static void EmitRing(
		ParticleEffect effect,
		Vector3 center,
		Vector3 axis,
		float unitScale,
		int count,
		float minRadiusJku,
		float maxRadiusJku,
		float pitchRangeDeg,
		float growthSpeed,
		float dotSize,
		float baseTimer,
		float fadeSpan,
		Color[] palette )
	{
		var dir = axis.LengthSquared > 1e-6f ? axis.Normal : Vector3.Forward;
		var refUp = MathF.Abs( dir.z ) < 0.9f ? Vector3.Up : Vector3.Right;
		var right = Vector3.Cross( dir, refUp ).Normal;
		var up = Vector3.Cross( right, dir ).Normal;

		float maxPitchRad = pitchRangeDeg * (MathF.PI / 180f);
		float angleStep = (MathF.PI * 2f) / Math.Max( 1, count );
		float randomPhase = Game.Random.Float( 0f, MathF.PI * 2f );

		for ( int i = 0; i < count; i++ )
		{
			float theta = randomPhase + (i + Game.Random.Float( -0.35f, 0.35f )) * angleStep;
			float tilt = Game.Random.Float( -maxPitchRad, maxPitchRad );
			float r0 = Game.Random.Float( minRadiusJku, maxRadiusJku ) * unitScale;

			float cosTilt = MathF.Cos( tilt );
			float sinTilt = MathF.Sin( tilt );
			var planeDir = right * MathF.Cos( theta ) + up * MathF.Sin( theta );
			var radialDir = (planeDir * cosTilt + dir * sinTilt).Normal;

			var p = effect.Emit( center + radialDir * r0, 0f );
			p.Velocity = radialDir * (r0 * growthSpeed);
			p.Size = new Vector3( dotSize );
			p.Color = palette[Game.Random.Int( 0, palette.Length - 1 )];
			p.Alpha = 1f;
			p.DeathTime = p.BornTime + baseTimer + Game.Random.Float( 0f, fadeSpan );
		}
	}

	private static Sprite GetOrCreateDotSprite()
	{
		if ( _dotSprite is not null )
			return _dotSprite;

		const int size = 8;
		var pixels = new byte[size * size * 4];
		const float center = (size - 1) * 0.5f;
		const float radius = 3.8f;

		for ( int y = 0; y < size; y++ )
		{
			for ( int x = 0; x < size; x++ )
			{
				float dx = x - center;
				float dy = y - center;
				float dist = MathF.Sqrt( dx * dx + dy * dy );
				byte alpha = dist <= radius ? (byte)255 : (byte)0;

				int idx = (y * size + x) * 4;
				pixels[idx] = 255;
				pixels[idx + 1] = 255;
				pixels[idx + 2] = 255;
				pixels[idx + 3] = alpha;
			}
		}

		var tex = Texture.Create( size, size, ImageFormat.RGBA8888 )
			.WithName( "sith_conc_ring_dot" )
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

		return _dotSprite = sprite;
	}
}
