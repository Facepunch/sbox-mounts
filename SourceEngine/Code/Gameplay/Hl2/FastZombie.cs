using System;

namespace Source1.Hl2;

public sealed class FastZombie : CreatureNpc
{
	[Sync( SyncFlags.FromHost )] GameObject SoundTarget { get; set; }
	SoundHandle _moan, _gurgle;
	TimeSince _sincePain = 10;
	float _startMoan, _startGurgle;
	bool _started, _recovering;

	protected override GameObject SelectCombatTarget()
	{
		var enemy = base.SelectCombatTarget();
		if ( !SoundTarget.IsValid() && enemy.IsValid() )
			PlayCreatureSound( "NPC_FastZombie.LeapAttack" );
		SoundTarget = enemy;
		return enemy;
	}

	protected override void PlayPainSound( Component.IDamageable.DamageEvent damage ) => BeginPain();

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void BeginPain()
	{
		_sincePain = 0;
		_startMoan = _moan?.Volume ?? 0.75f;
		_startGurgle = _gurgle?.Volume ?? 0;
		_recovering = true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		UpdateVoiceLayers();
	}

	void UpdateVoiceLayers()
	{
		if ( Application.IsHeadless ) return;
		if ( Health <= 0 )
		{
			StopLoops();
			return;
		}
		if ( !_started )
		{
			_moan = StartLoop( "NPC_FastZombie.Moan1", 0.75f );
			_gurgle = StartLoop( "NPC_FastZombie.Gurgle", 0 );
			if ( _moan is not null ) _moan.Pitch = 0.35f;
			_started = true;
		}

		var combat = SoundTarget.IsValid();
		var distance = combat ? WorldPosition.Distance( SoundTarget.WorldPosition ) - 26 : 480;
		var pitch = distance < 480 ? 0.7f + 0.6f * Math.Clamp( 1 - distance / 480, 0, 1 ) : 0.35f;
		if ( _moan is not null )
			_moan.Pitch = _moan.Pitch.LerpTo( pitch, Math.Clamp( Time.Delta * 4, 0, 1 ) );

		float elapsed = _sincePain;
		float moan = combat ? 1 : 0.75f, gurgle = 0;
		if ( _recovering )
		{
			var rise = Math.Clamp( elapsed / 0.1f, 0, 1 );
			var fall = Math.Clamp( elapsed - 0.1f, 0, 1 );
			moan = elapsed < 0.1f ? _startMoan * (1 - rise) : fall;
			gurgle = elapsed < 0.1f ? _startGurgle.LerpTo( 1, rise ) : 1 - fall;
			if ( elapsed >= 1.1f ) _recovering = false;
		}
		if ( _moan is not null ) _moan.Volume = moan;
		if ( _gurgle is not null ) _gurgle.Volume = gurgle;
	}

	SoundHandle StartLoop( string name, float volume )
	{
		if ( Sounds.Sound( name, MountContent.Of( GameObject ) ) is not { } sound ) return null;
		var handle = GameObject.PlaySound( sound );
		if ( handle is not null ) handle.Volume = volume;
		return handle;
	}

	protected override void OnDisabled()
	{
		StopLoops();
		base.OnDisabled();
	}

	void StopLoops()
	{
		_moan?.Stop();
		_gurgle?.Stop();
		_moan = _gurgle = null;
		_started = _recovering = false;
	}
}
