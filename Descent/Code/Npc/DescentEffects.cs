using System;

namespace Descent;

public partial class GameMount
{
	internal readonly string[] SoundPaths = new string[250];
	readonly Dictionary<int, Sprite> _sprites = [];
	internal Sprite Frame( int bitmap )
	{
		if ( (uint)bitmap >= Pig.Bitmaps.Count ) return null;
		if ( !_sprites.TryGetValue( bitmap, out var sprite ) )
			_sprites[bitmap] = sprite = Sprite.FromTexture( Texture.Load( TexturePath( bitmap ) ) );
		return sprite;
	}
}

[Library]
internal static class DescentEffects
{
	[Rpc.Broadcast( NetFlags.HostOnly )]
	public static void PlayGameSound( int sound, Vector3 pos )
	{
		var host = GameMount.Current;
		if ( Application.IsHeadless || host?.Pig is null ) return;
		int index = host.Pig.SoundIndex( sound );
		if ( (uint)index >= host.Pig.Sounds.Count || SoundFile.Load( host.SoundPaths[index] ) is not { } sample ) return;
		var handle = Sound.PlayFile( sample );
		if ( handle.IsValid() ) handle.Position = pos;
	}

	public static void PlayClip( int id, Vector3 pos, float radius, float delay = 0,
		DescentRobot owner = null, int gun = 0, float flash = 0 )
	{
		// Keep Lua's LocalOrigin in the firing tick's coordinate frame. By the
		// time the RPC arrives the guest can be displaying a different rotation.
		Vector3? offset = owner.IsValid() && gun <= 0 ? owner.WorldTransform.PointToLocal( pos ) : null;
		BroadcastClip( id, pos, radius, delay, owner, gun, flash, offset );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BroadcastClip( int id, Vector3 pos, float radius, float delay,
		DescentRobot owner, int gun, float flash, Vector3? offset )
	{
		if ( Application.IsHeadless || GameMount.Current?.Pig is not { } pig ) return;
		var clip = pig.ClipFrame( id, 0 );
		if ( clip.Duration <= 0 && flash <= 0 ) return;
		if ( owner.IsValid() && offset.HasValue ) pos = owner.WorldTransform.PointToWorld( offset.Value );
		var effects = Game.ActiveScene.GetOrAddComponent<DescentVisuals>();
		effects.Rent( pos ).Setup( id, MathF.Max( radius, 1 ), clip.Duration, delay, owner, gun, flash, offset.GetValueOrDefault() );
	}
}

// Only local vclips are reusable. Shots retain their network identity and
// simulation callbacks. Each scene drives presentation once per render update.
[Hide]
public sealed class DescentVisuals : Component
{
	internal readonly List<DescentShot> Animated = new();
	internal readonly List<DescentClip> ActiveClips = new();
	readonly Stack<DescentClip> _idle = new();
	float _trimAt;

	internal DescentClip Rent( Vector3 position )
	{
		while ( _idle.TryPop( out var clip ) )
		{
			if ( !clip.IsValid() ) continue;
			clip.WorldPosition = position;
			clip.GameObject.Transform.ClearInterpolation();
			clip.GameObject.Enabled = true;
			return clip;
		}
		var go = new GameObject( true, "Descent vclip" ) { WorldPosition = position, NetworkMode = NetworkMode.Never };
		return go.AddComponent<DescentClip>();
	}

	protected override void OnUpdate()
	{
		var now = Time.Now;
		var pig = GameMount.Current?.Pig;
		if ( pig is not null )
			foreach ( var shot in Animated ) shot.UpdateSpriteFrame( now );
		// Disabling a clip immediately unregisters it. Iterate backwards so
		// the next live attachment is never skipped.
		for ( int i = ActiveClips.Count - 1; i >= 0; --i )
		{
			var clip = ActiveClips[i];
			if ( pig is not null && clip.UpdateVisual( now, pig ) ) continue;
			clip.GameObject.Enabled = false;
			clip.ResetVisual();
			if ( pig is null || _idle.Count >= 64 || clip.GameObject.Tags.Has( DescentLevel.OutsideTag ) ) clip.GameObject.Destroy();
			else
			{
				_idle.Push( clip );
				_trimAt = now + 2;
			}
		}
		if ( _idle.Count > 0 && (pig is null || now >= _trimAt) ) Trim();
	}

	void Trim()
	{
		while ( _idle.TryPop( out var clip ) )
			if ( clip.IsValid() ) clip.GameObject.Destroy();
	}

	protected override void OnDestroy() => Trim();
}

// effects/descent_source_vclip. Only these transient effects own their GameObject.
public sealed class DescentClip : Component
{
	int _clip, _frame = -1, _gun;
	float _start, _duration, _flash, _radius;
	SpriteRenderer _renderer;
	PointLight _light;
	DescentRobot _owner;
	Vector3 _offset;
	DescentVisuals _visuals;
	internal int LightSegment = -1;
	internal Guid LightGeneration;
	internal int MineIntensity( PigFile pig, float now )
	{
		// Station flashes have their own synchronized source and expiry.
		if ( _duration <= 0 || now < _start ) return 0;
		// LIGHTING.C casts the muzzle flash independently of the vclip.
		int flash = _flash > 0 ? Math.Max( 0, 65536 / 3 - (int)((now - _start) * 65536) ) * 9 : 0;
		if ( _clip == 10 || now >= _start + _duration ) return flash;
		int light = (int)(pig.ClipLight( _clip ) * 65536);
		int left = (int)((_duration - (now - _start)) * 65536);
		return flash + (left >= 4 * 65536 ? light : (int)((((long)left << 16) / Math.Max( 1, (int)(_duration * 65536) ) * light) >> 16));
	}

	protected override void OnEnabled()
	{
		_visuals = Scene.GetOrAddComponent<DescentVisuals>();
		_visuals.ActiveClips.Add( this );
	}

	protected override void OnDisabled()
	{
		_visuals?.ActiveClips.Remove( this );
		_visuals = null;
	}

	internal void ResetVisual()
	{
		_owner = null;
		_frame = -1;
		if ( _renderer.IsValid() )
		{
			_renderer.Enabled = false;
			_renderer.Sprite = null;
		}
		if ( _light.IsValid() ) _light.Enabled = false;
	}

	// Lua uses UnlitGeneric with $alphatest and $alphatestreference 0.5
	// for powerups, proximity mines, weapon blobs and animated vclips.
	internal static SpriteRenderer CreateCutout( GameObject go )
	{
		var sprite = go.AddComponent<SpriteRenderer>();
		sprite.Opaque = true;
		sprite.AlphaCutoff = 0.5f;
		sprite.Lighting = sprite.Shadows = false;
		return sprite;
	}

	internal static SpriteRenderer CreateSprite( GameObject go, int id, float radius, SpriteRenderer existing = null )
	{
		var pig = GameMount.Current.Pig;
		var clip = pig.ClipFrame( id, 0 );
		if ( clip.Count == 0 || (uint)clip.Bitmap >= pig.Bitmaps.Count )
		{
			if ( existing.IsValid() ) existing.Destroy();
			return null;
		}
		var sprite = existing.IsValid() ? existing : CreateCutout( go );
		// SpriteRenderer fits the texture inside Size. Its longest side spans the diameter.
		sprite.Size = new Vector2( 2 * radius );
		sprite.Billboard = pig.ClipIsRod( id ) ? SpriteRenderer.BillboardMode.YOnly : SpriteRenderer.BillboardMode.Always;
		return sprite;
	}

	internal static PointLight CreateLight( GameObject go, float intensity, float radius )
	{
		var light = go.AddComponent<PointLight>();
		light.Shadows = false;
		SetLight( light, intensity, radius );
		return light;
	}
	static void SetLight( PointLight light, float intensity, float radius )
	{
		var size = MathF.Min( MathF.Max( radius * 16, intensity * 256 ), 384 );
		if ( light.Radius != size ) light.Radius = size;
		var color = new Color( 1, 232f / 255, 192f / 255 ) * Math.Clamp( intensity * 0.5f, 0.5f, 4 );
		if ( !light.LightColor.Equals( color ) ) light.LightColor = color;
	}

	internal void Setup( int id, float radius, float duration, float delay, DescentRobot owner, int gun, float flash, Vector3 offset )
	{
		_clip = id;
		LightSegment = -1;
		LightGeneration = owner.IsValid() && owner.MineOwner.IsValid() ? owner.MineOwner.ShotGeneration : Guid.Empty;
		_start = Time.Now + delay;
		_duration = duration;
		_radius = radius;
		_flash = flash;
		_owner = owner;
		_gun = gun;
		_offset = offset;
		if ( duration > 0 )
		{
			_renderer = CreateSprite( GameObject, id, radius, _renderer );
			if ( _renderer.IsValid() ) _renderer.Enabled = false;
		}
		if ( gun > 0 && owner.IsValid() && owner.MuzzleEffectPosition( gun ) is { } muzzle )
			WorldPosition = muzzle;
	}

	internal bool UpdateVisual( float now, PigFile pig )
	{
		float age = now - _start;
		if ( age >= _duration && (_flash <= 0 || age >= 1f / 3) ) return false;
		if ( age < 0 ) return true;
		if ( _owner.IsValid() )
		{
			// Lua keeps the last muzzle position while its attachment is unavailable.
			var point = _gun <= 0 ? _owner.WorldTransform.PointToWorld( _offset ) : _owner.MuzzleEffectPosition( _gun );
			if ( point is { } pos && !WorldPosition.Equals( pos ) ) WorldPosition = pos;
		}
		float remaining = MathF.Max( _duration - age, 0 );
		if ( _renderer.IsValid() )
		{
			if ( remaining > 0 ) UpdateSprite( _renderer, _clip, remaining, ref _frame );
			if ( _renderer.Enabled != (remaining > 0) ) _renderer.Enabled = remaining > 0;
		}
		float intensity = _duration > 0 ? pig.ClipLight( _clip ) * remaining / _duration : 0;
		intensity = MathF.Max( intensity, _flash * MathF.Max( 1 - age * 3, 0 ) );
		if ( intensity <= 0 )
		{
			if ( _light.IsValid() && _light.Enabled ) _light.Enabled = false;
		}
		else if ( !_light.IsValid() ) _light = CreateLight( GameObject, intensity, _radius );
		else
		{
			SetLight( _light, intensity, _radius );
			if ( !_light.Enabled ) _light.Enabled = true;
		}
		return true;
	}

	internal static void UpdateSprite( SpriteRenderer renderer, int id, float remaining, ref int previous )
	{
		var host = GameMount.Current;
		var clip = host.Pig.ClipFrame( id, 0 );
		if ( clip.Duration <= 0 || clip.Count <= 0 ) return;
		float left = remaining % clip.Duration;
		if ( left == 0 && remaining > 0 ) left = clip.Duration;
		int last = clip.Count - 1;
		int frame = last - (int)MathF.Floor( last * Math.Clamp( left / clip.Duration, 0, 1 ) );
		if ( frame == previous ) return;
		previous = frame;
		renderer.Sprite = host.Frame( host.Pig.ClipFrame( id, frame ).Bitmap );
	}
}

public sealed partial class DescentRobot
{
	float _hitEffectAt;
	static void PlayClip( int id, Vector3 position, float radius, bool sound = false )
	{
		DescentEffects.PlayClip( id, position, radius );
		if ( sound ) DescentEffects.PlayGameSound( GameMount.Current.Pig.ClipSound( id ), position );
	}
	void PlayWeaponHitEffect( Vector3? position )
	{
		if ( Time.Now < _hitEffectAt ) return;
		_hitEffectAt = Time.Now + 0.08f;
		DescentEffects.PlayClip( Info.Explosion1VClip, position ?? Center, VisualRadius * 3 / 8, 0, this );
		DescentEffects.PlayGameSound( Info.Explosion1Sound, position ?? Center );
	}
}
