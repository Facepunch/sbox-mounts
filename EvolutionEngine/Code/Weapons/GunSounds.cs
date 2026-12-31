using System;

namespace EvolutionEngine;

/// <summary>Plays the game's sounds for a gun. The Sandbox game has room for one sound per shot, and guns of the game make several.</summary>
public sealed class GunSounds : Component, BaseCombatWeapon.IEvents
{
	/// <summary>The weapon's entry in Packages.bin.</summary>
	[Property] public string GamePath { get; set; }

	WeaponSounds _sounds;
	SoundSource _source;
	BaseCombatWeapon _weapon;

	readonly List<(TimeUntil Until, WarframeSound Sound)> _planned = [];
	bool _reloading;
	int _clip;

	bool IsOwn => !IsProxy && GetComponentInParent<PlayerController>() is not null;

	protected override void OnStart() => Prepare();

	/// <summary>A weapon can be drawn before it has started.</summary>
	/// <returns>Whether there are sounds to play.</returns>
	bool Prepare()
	{
		if ( _source is not null || Application.IsDedicatedServer ) return _sounds is not null;
		_weapon = GetComponent<BaseCombatWeapon>( true );
		_source = new( GameObject );
		_sounds = (Sandbox.Mounting.Directory.Get( "warframe" ) as WarframeMount)?.Sounds?.Weapon( GamePath );
		if ( _weapon.IsValid() ) _weapon.DryFireSound = _sounds?.DryFire?.Event;
		return _sounds is not null;
	}

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( !Prepare() || weapon != _weapon ) return;
		switch ( name )
		{
			case WeaponEvents.Deploy:
				_source.Play( _sounds.Equip, IsOwn );
				break;
			case WeaponEvents.Attack:
				PlayShot();
				break;
			case WeaponEvents.Reload:
				StartReload();
				break;
			case WeaponEvents.ReloadCancel or WeaponEvents.Holster:
				_planned.Clear();
				_reloading = false;
				break;
		}
	}

	void PlayShot() => _sounds.PlayShot( _source, IsOwn, _weapon.ClipMaxSize > 0 ? _weapon.Clip1 / (float)_weapon.ClipMaxSize : 1 );

	// ---- Reloads ----

	bool LoadsShells => _weapon.IncrementalReloading && _sounds.ReloadShell.Length > 0;

	void StartReload()
	{
		_planned.Clear();
		(_reloading, _clip) = (true, _weapon.Clip1);
		if ( LoadsShells )
		{
			Plan( _sounds.Reload, _weapon.ReloadTime );
			Plan( _sounds.ReloadShell, _weapon.ReloadTime );
			return;
		}
		// A gun that takes a magazine can borrow the hands of one that loads shells, and then needs a while for each of them.
		int steps = _weapon.IncrementalReloading ? Math.Max( Math.Min( _weapon.ClipMaxSize - _weapon.Clip1, _weapon.Ammo1 ), 1 ) : 1;
		Plan( _sounds.Reload, _weapon.ReloadTime * steps );
	}

	void Plan( ReloadSound[] sounds, float duration )
	{
		foreach ( var sound in sounds ) _planned.Add( (sound.Time * duration, sound.Sound) );
	}

	protected override void OnUpdate()
	{
		if ( _sounds is null ) return;
		if ( _reloading && LoadsShells )
		{
			if ( _weapon.Clip1 > _clip && _weapon.IsReloading ) Plan( _sounds.ReloadShell, _weapon.ReloadTime );
			_clip = _weapon.Clip1;
		}
		if ( _reloading && !_weapon.IsReloading )
		{
			_reloading = false;
			// The last shell is in, so the one that was planned after it doesn't come.
			if ( LoadsShells )
			{
				_planned.Clear();
				Plan( _sounds.ReloadEnd, 0.5f );
			}
		}
		for ( int i = 0; i < _planned.Count; i++ )
		{
			if ( _planned[i].Until > 0 ) continue;
			_source.Play( _planned[i].Sound, IsOwn );
			_planned.RemoveAt( i-- );
		}
	}
}
