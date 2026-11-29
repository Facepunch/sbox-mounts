using System;

namespace Source1.R2;

/// <summary>
/// A Titanfall 2 gun's shot sounds, from the keys its weapon script sets (client.dll's weapon settings): every shot plays
/// fire_sound_1 to 3 for how it's heard, _player_1p by the holder, _npc from an NPC, _player_3p by anyone else, the bare key
/// where that one isn't set (an empty value means none). A run of shots starts with fire_sound_first_shot and
/// burst_or_looping_fire_sound_start, holds the middle while it keeps firing and plays the end once it stops (see
/// <see cref="FiringSounds"/>). The holder's shot fired with N rounds in the clip adds low_ammo_sound_name_N.
/// Each event plays voice by voice through <see cref="MilesPlayer"/>, in place of the premixed attack sound.
/// </summary>
public sealed partial class Firearm
{
	bool _soundsLoaded;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		LoadSounds();
	}

	void LoadSounds()
	{
		if ( _soundsLoaded || Script?.SoundKeys is not { Count: > 0 } keys ) return;
		_soundsLoaded = true;
		MilesPlayer.Preload( keys.Where( x => x.Key.Contains( "fire_sound", StringComparison.OrdinalIgnoreCase )
			|| x.Key.StartsWith( "low_ammo_sound_name", StringComparison.OrdinalIgnoreCase ) ).Select( x => x.Value ) );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		_sinceFired = 0;
		if ( shot.NoEvents || Application.IsDedicatedServer || Script?.SoundKeys is not { Count: > 0 } keys || MilesPlayer.Bank is null )
		{
			base.OnShootEffects( shot );
			return;
		}
		var attack = AttackSound;
		AttackSound = null;
		try
		{
			base.OnShootEffects( shot );
		}
		finally
		{
			AttackSound = attack;
		}
		LoadSounds();
		PlayShotSounds( keys );
	}

	void PlayShotSounds( IReadOnlyDictionary<string, string> keys )
	{
		var (fire, burst, world) = NpcControlled ? ("_npc", "_npc", true) : LocalPlayer ? ("_player_1p", "_1p", false) : ("_player_3p", "_3p", true);
		string Sound( string key, string view ) => keys.TryGetValue( key + view, out var named ) ? named : keys.GetValueOrDefault( key );
		// Miles controllers the game sets on weapon events: the low-ammo layers follow how full the clip is.
		var controllers = new Dictionary<string, float> { ["AmmoClipPct"] = ClipMaxSize > 0 ? 100f * Math.Max( Clip1, 0 ) / ClipMaxSize : 100 };

		var run = GetComponent<FiringSounds>( true );
		if ( !run.IsValid() )
		{
			MilesPlayer.Play( Sound( "fire_sound_first_shot", fire ), GameObject, world, controllers: controllers );
			run = AddComponent<FiringSounds>();
			run.Begin( Sound( "burst_or_looping_fire_sound_start", burst ), Sound( "burst_or_looping_fire_sound_middle", burst ),
				Sound( "burst_or_looping_fire_sound_end", burst ), world, controllers );
		}
		// The next shot is due a cycle later; a little past that and the run has stopped.
		run.Shot( Math.Max( PrimaryDelay, 0.05f ) * 1.25f + 0.03f );

		for ( var i = 1; i <= 3; i++ )
			MilesPlayer.Play( Sound( $"fire_sound_{i}", fire ), GameObject, world, controllers: controllers );
		if ( !world && keys.TryGetValue( $"low_ammo_sound_name_{Clip1 + 1}", out var lowAmmo ) )
			MilesPlayer.Play( lowAmmo, GameObject, world, controllers: controllers );
	}
}

/// <summary>
/// A gun's run of shots: its burst_or_looping start, the middle's voices held while shots keep coming (a voice with a loop
/// count stops after that many passes), then the end once a shot is overdue. Holstering cuts the loop without an end.
/// The loop's low-ammo voice follows the AmmoClipPct controller it was started with.
/// </summary>
[Hide]
public sealed class FiringSounds : Component
{
	readonly List<MilesPlayer.Voice> _loop = [];
	string _end;
	bool _world;
	IReadOnlyDictionary<string, float> _controllers;
	bool _done;
	float _gap;
	TimeSince _sinceShot;

	internal void Begin( string start, string middle, string end, bool world, IReadOnlyDictionary<string, float> controllers )
	{
		_end = end;
		_world = world;
		_controllers = controllers;
		MilesPlayer.Play( start, GameObject, world, controllers: controllers );
		_loop.AddRange( MilesPlayer.Play( middle, GameObject, world, controllers: controllers ) );
	}

	internal void Shot( float gap )
	{
		_gap = gap;
		_sinceShot = 0;
	}

	protected override void OnUpdate()
	{
		if ( _sinceShot > _gap )
		{
			Finish( true );
			return;
		}
		foreach ( var voice in _loop.Where( x => x.StopAt is { } at && at <= 0 ).ToList() )
		{
			voice.Handle.Stop( 0.05f );
			_loop.Remove( voice );
		}
	}

	protected override void OnDisabled() => Finish( false );

	void Finish( bool end )
	{
		if ( _done ) return;
		_done = true;
		foreach ( var voice in _loop )
			if ( voice.Handle.IsValid() ) voice.Handle.Stop( 0.05f );
		_loop.Clear();
		if ( end ) MilesPlayer.Play( _end, GameObject, _world, controllers: _controllers );
		Destroy();
	}
}
