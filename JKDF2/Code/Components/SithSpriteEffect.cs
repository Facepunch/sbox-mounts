using System;
using SithEngine.Sith;

namespace SithEngine;

[Title( "Sith Sprite" )]
[Category( "Sith Engine" )]
[Icon( "flare" )]
[Library( "sith_sprite_effect" )]
public sealed class SithSpriteEffect : Component
{
	[Property] public string SpriteUrl { get; set; }
	[Property] public Vector2 Size { get; set; } = new Vector2( 40f, 40f );
	[Property] public float CameraPullOffset { get; set; } = 12f;
	[Property] public float VerticalOffset { get; set; } = 0f;
	[Property] public float Lifetime { get; set; } = 0.5f;
	[Property] public bool PlayOnce { get; set; } = true;
	[Property] public bool Fullbright { get; set; } = true;
	[Property] public bool Additive { get; set; } = false;
	[Property] public Color Tint { get; set; } = Color.White;
	[Property] public Color FlashLightColor { get; set; } = Color.Transparent;
	[Property] public float FlashLightRadius { get; set; } = 0f;
	[Property] public float FlashBlastTime { get; set; } = 0.3f;

	/// <summary>Constant drift, e.g. the rise of a JKDF2 bubble.</summary>
	[Property] public Vector3 Velocity { get; set; }

	/// <summary>Destroy the sprite once it leaves water (JKDF2 thing flag 0x10000000, water creature).</summary>
	[Property] public bool DestroyOutsideWater { get; set; }

	private float _age;
	private Vector3 _anchorPos;
	private SpriteRenderer _renderer;
	private PointLight _flashLight;

	protected override void OnStart()
	{
		_age = 0f;
		_anchorPos = WorldPosition + Vector3.Up * VerticalOffset;

		if ( !string.IsNullOrWhiteSpace( SpriteUrl ) )
		{
			var sprite = ResourceLibrary.Get<Sprite>( SpriteUrl ) ?? GameResource.Load<Sprite>( SpriteUrl );
			if ( sprite is not null )
			{
				_renderer = GameObject.Components.GetOrCreate<SpriteRenderer>();
				_renderer.Sprite = sprite;
				_renderer.Size = Size;
				_renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
				_renderer.Billboard = SpriteRenderer.BillboardMode.Always;
				_renderer.Lighting = !Fullbright;
				_renderer.Opaque = false;
				_renderer.Additive = Additive;
				_renderer.Color = Tint;
				_renderer.Shadows = false;

				if ( PlayOnce && Lifetime > 0f && _renderer.CurrentAnimation is { Frames.Count: > 1, FrameRate: > 0f } anim )
				{
					_renderer.PlaybackSpeed = anim.Frames.Count / (Lifetime * anim.FrameRate);
				}
			}
		}

		if ( FlashLightRadius > 0f && FlashLightColor.a > 0f )
		{
			_flashLight = GameObject.Components.GetOrCreate<PointLight>();
			_flashLight.Radius = FlashLightRadius;
			_flashLight.LightColor = FlashLightColor;
		}

		UpdateCameraPull();
	}

	protected override void OnUpdate()
	{
		_age += Time.Delta;
		if ( Velocity.LengthSquared > 0f )
			_anchorPos += Velocity * Time.Delta;

		if ( DestroyOutsideWater && !SithWaterVolume.IsUnderwater( Scene, _anchorPos ) )
		{
			GameObject.Destroy();
			return;
		}

		UpdateCameraPull();

		if ( _flashLight.IsValid() )
		{
			float dur = FlashBlastTime > 0f ? FlashBlastTime : MathF.Max( 0.05f, Lifetime );
			float lightT = Math.Clamp( _age / dur, 0f, 1f );
			_flashLight.LightColor = FlashLightColor * (1f - lightT);
		}

		if ( Lifetime > 0f && _age >= Lifetime )
		{
			GameObject.Destroy();
		}
	}

	private void UpdateCameraPull()
	{
		if ( CameraPullOffset <= 0f || Scene?.Camera is not { IsValid: true } cam )
		{
			WorldPosition = _anchorPos;
			return;
		}

		var toCam = cam.WorldPosition - _anchorPos;
		float len = toCam.Length;
		if ( len > 1e-3f )
			WorldPosition = _anchorPos + (toCam / len) * MathF.Min( CameraPullOffset, len * 0.5f );
		else
			WorldPosition = _anchorPos;
	}

	public static SithSpriteEffect Spawn(
		Scene scene,
		SithMount mount,
		string sprName,
		Vector3 worldPos,
		Vector3 surfaceNormal,
		float lifetime = 0.5f,
		Color? lightColor = null,
		float lightRadius = 0f,
		float blastTime = 0.3f )
	{
		if ( scene is null || mount is null || string.IsNullOrWhiteSpace( sprName ) )
			return null;

		if ( !mount.FindSprite( sprName, out var spr, out var spriteUrl ) )
			return null;

		float scale = mount.UnitScale;
		var normalOffset = surfaceNormal.LengthSquared > 1e-4f ? surfaceNormal.Normal * 1.5f : Vector3.Zero;
		var go = new GameObject( true, Path.GetFileNameWithoutExtension( sprName ) )
		{
			Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked,
			WorldPosition = worldPos + normalOffset
		};

		var fx = go.AddComponent<SithSpriteEffect>();
		fx.SpriteUrl = spriteUrl;
		fx.Size = new Vector2( spr.WidthJku * scale, spr.HeightJku * scale );
		fx.CameraPullOffset = MathF.Max( 2f, MathF.Abs( spr.Offset.y ) * scale );
		fx.VerticalOffset = spr.Offset.z * scale;
		fx.Lifetime = lifetime;
		fx.PlayOnce = lifetime > 0f;
		fx.Fullbright = spr.IsFullbright;
		fx.Additive = false;
		fx.FlashLightColor = lightColor ?? Color.Transparent;
		fx.FlashLightRadius = lightRadius;
		fx.FlashBlastTime = blastTime;
		return fx;
	}
}
