namespace Source1.Bgt;

public sealed class DamagePill : Pill
{
	protected override void Apply( GameObject target ) => Activate<DamageBoost>( target );
}

[Hide]
public sealed class DamageBoost : PillEffect, Component.IDamageable.IEvents
{
	GameObject _glow;
	SoundHandle _sound;
	bool _playing;

	void IDamageable.IEvents.OnDamaging( IDamageable.DamageEvent hit )
	{
		if ( Expires > 0 && hit.Instigator == GameObject ) hit.AcceptedDamage *= 4;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( Expires <= 0 )
		{
			if ( _playing ) { Stop(); Play( "Stop" ); }
			return;
		}
		if ( !_playing )
		{
			_playing = true;
			_sound = Play( "Use" );
		}
		if ( _glow.IsValid() || GetComponent<PlayerController>()?.Renderer is not { } body ) return;
		var hand = body.GetAttachmentObject( "weapon_bone" ) ?? body.GetAttachmentObject( "hold_R" );
		_glow = MountedEffects.Attach( "handglow", hand, "bgt" );
	}

	SoundHandle Play( string suffix ) => Sounds.Sound( $"Aid_DamageBoost.{suffix}", "bgt" ) is { } sound
		? GameObject.PlaySound( sound ) : null;

	protected override void OnDisabled() => Stop();

	void Stop()
	{
		_glow?.Destroy();
		_glow = null;
		_sound?.Stop();
		_sound = null;
		_playing = false;
	}
}
