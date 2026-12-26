using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

partial class WarframeMelee : BaseCombatWeapon.IEvents
{
	const string SwingEvent = "StartMeleeSweep";

	WeaponSounds _sounds;
	SoundSource _source;

	WeaponSounds Sounds
	{
		get
		{
			if ( _sounds is null && !string.IsNullOrEmpty( GamePath ) && !Application.IsDedicatedServer )
				_sounds = (Sandbox.Mounting.Directory.Get( "warframe" ) as WarframeMount)?.Sounds?.Weapon( GamePath );
			return _sounds;
		}
	}

	void PlayOwn( WarframeSound sound ) => (_source ??= new( GameObject )).Play( sound, !IsProxy && Owner.IsValid() );

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( weapon == this && name == WeaponEvents.Deploy ) PlayOwn( Sounds?.ForEvent( "MeleeEquip", 0 ) ?? Sounds?.Equip );
	}

	/// <summary>Clips say when a weapon makes a sound.</summary>
	/// <returns>Whether any of the events has a sound, also when it is not its time yet.</returns>
	bool PlayEvents( TimedEvent[] events, float before )
	{
		bool any = false;
		foreach ( var (time, name, param) in events )
		{
			// Hands sound alike, unless the weapon says otherwise.
			if ( (Sounds?.ForEvent( name, param ) ?? (param is 0 or 1 ? Sounds?.ForEvent( name, 1 - param ) : null)) is not { } sound ) continue;
			any = true;
			if ( time >= before && time < _progress ) PlayOwn( sound );
		}
		return any;
	}

	void PlaySwings( float before )
	{
		if ( PlayEvents( _attack.Events, before ) ) return;
		foreach ( var sweep in _attack.Sweeps )
			if ( sweep.Start >= before && sweep.Start < _progress ) PlayOwn( Sounds?.ForEvent( SwingEvent, 0 ) );
	}

	void PlayFall() => PlayOwn( _move == MeleeMove.HeavySlam ? Sounds?.HeavySlamStart : Sounds?.SlamStart );

	void PlaySlam( Vector3 position, bool heavy )
	{
		if ( (heavy ? Sounds?.HeavySlam ?? Sounds?.Slam : Sounds?.Slam ?? Sounds?.HeavySlam) is { } sound ) Sound.Play( sound.Event, position );
	}

	void PlayHit( in ShotEffect shot )
	{
		if ( Sounds is null ) return;
		foreach ( var sound in Sounds.ForHit( WeaponEffects.MaterialOf( shot.Surface, shot.HitObject ) ) ) Sound.Play( sound.Event, shot.HitPosition );
	}
}
