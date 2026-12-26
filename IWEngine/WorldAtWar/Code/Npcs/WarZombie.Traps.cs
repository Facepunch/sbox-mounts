namespace WorldAtWar;

// What traps do to them. Nobody gets points for that.
public sealed partial class WarZombie
{
	internal const string Jolt = "env/electrical/fx_elec_player_md", SmallJolt = "env/electrical/fx_elec_player_sm", LogHit = "maps/zombie/fx_zombie_log_trp";
	/// <summary>They go on for up to this long after they touch an electric barrier.</summary>
	const float LastSteps = 1.25f, JoltTime = 1, CryDelay = 0.15f;
	const float TrapFire = 0.09f, TrapJolt = 0.5f;
	const int MostBurning = 6;

	TimeUntil _doom;
	bool _doomed, _doomBurns;
	Vector3? _fling;

	/// <summary>A trap has it already.</summary>
	internal bool IsDoomed => _doomed;

	internal void Electrocute()
	{
		if ( _doomed || !CanSuffer ) return;
		_doomed = true;
		_doom = Game.Random.Float( 0, LastSteps );
		_doomBurns = Game.Random.Float() < TrapFire && Scene.GetAllComponents<WarZombie>().Count( x => x._doomBurns ) < MostBurning;
		if ( _doomBurns ) ShowFire();
		ShowDoom( _doomBurns, !_doomBurns && !IsHound && Game.Random.Float() < TrapJolt );
	}

	void MeetDoom()
	{
		if ( !_doomed || !_doom || Dying || Health <= 0 ) return;
		if ( !_doomBurns && IsOrdinary )
			Lose( Game.Random.FromArray( new[] { Gibs.Guts, Gibs.RightArm, Gibs.LeftArm, Gibs.RightLeg, Gibs.LeftLeg, Gibs.Legs, Gibs.Head } ), Vector3.Up, null );
		if ( !_doomBurns ) ZombiesMode.AnnounceAt( "zombie_arc", Middle );
		((IDamageable)this).OnDamage( new DamageInfo { Damage = Health + 666, Origin = WorldPosition, Position = Middle } );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowDoom( bool burns, bool jolts )
	{
		if ( Application.IsDedicatedServer ) return;
		Library?.PlayAt( burns ? "ignite" : "zombie_arc", Middle );
		if ( jolts ) _ = Crackle( Scene, Middle );
	}

	/// <summary>Lightning runs over it, also over what's left of it.</summary>
	async Task Crackle( Scene scene, Vector3 at )
	{
		void show( string effect, string bone )
		{
			TimeSince since = 0;
			EffectSystem.PlayOn( scene, effect, () => since < JoltTime ? PlaceOf( bone ) : null );
		}

		show( Jolt, Game.Random.FromArray( new[] { "j_elbow_le", "j_elbow_ri", "j_knee_ri", "j_knee_le" } ) );
		Library?.PlayAt( "elec_jib_zombie", at );
		await GameTask.DelaySeconds( CryDelay );
		if ( !scene.IsValid() ) return;
		foreach ( var sound in new[] { "elec_vocals", "zombie_arc", "exp_jib_zombie" } ) Library?.PlayAt( sound, at );
		await GameTask.DelaySeconds( JoltTime - CryDelay );
		if ( !scene.IsValid() || !this.IsValid() && !_corpse.IsValid() ) return;
		Library?.PlayAt( "elec_jib_zombie", at );
		foreach ( var bone in new[] { "j_wrist_ri", "j_wrist_le", "j_ankle_ri", "j_ankle_le" }.OrderBy( x => Game.Random.Float() ).Take( 2 ) ) show( SmallJolt, bone );
	}

	/// <summary>Something hits it, and it flies away.</summary>
	/// <param name="log">It was the log, which makes them scream.</param>
	internal void Fling( Vector3 way, bool log = true )
	{
		if ( _doomed || !CanSuffer ) return;
		_doomed = true;
		TakeOff( way, log );
		((IDamageable)this).OnDamage( new DamageInfo { Damage = Health + 600, Origin = WorldPosition, Position = Middle } );
	}

	/// <summary>This arrives before the news of the death, so that every machine throws its own body.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void TakeOff( Vector3 way, bool log )
	{
		_fling = way;
		if ( !log || Application.IsDedicatedServer ) return;
		Library?.PlayAt( "flogger_vocals", Middle );
		EffectSystem.Play( Scene, LogHit, new Transform( WorldPosition, WorldRotation ) );
	}
}
