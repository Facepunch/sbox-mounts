namespace IWEngine.WorldAtWar;

/// <summary>Lets players walk, sprint and lie down like in the game, when a server wants that.</summary>
[Hide]
public sealed class SprintSystem : GameObjectSystem<SprintSystem>
{
	[Title( "World at War Movement" ), Group( "World at War" ), Order( -2 )]
	[ConVar( "waw.movement", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Walk, sprint, crouch and crawl like in World at War, also outside of its zombies mode." )]
	public static bool Enabled { get; set; }
	[Title( "Zombies Movement" ), Group( "World at War" ), Order( -5 )]
	[ConVar( "waw.zombies_movement", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Zombies Mode, walk, sprint, crouch and crawl like in World at War. Turn it off to move like in Sandbox." )]
	public static bool InZombies { get; set; } = true;

	/// <summary>The rounds have a setting of their own.</summary>
	internal static bool IsOn => ZombiesMode.IsRunning ? InZombies : Enabled;

	/// <summary>Another game has a match, which decides about players.</summary>
	internal static bool IsOutdone => RunningMatches.IsElsewhere( typeof( SprintSystem ) );

	public SprintSystem( Scene scene ) : base( scene )
	{
		RunningMatches.Add( typeof( SprintSystem ), () => ZombiesMode.IsRunning );
		Listen( Stage.StartFixedUpdate, 0, Attach, "World at War movement" );
	}

	/// <summary>The same things of other games, which would otherwise take over from Sandbox's own.</summary>
	const string OtherMove = "SoldierMove", OtherBody = "SoldierBody";
	readonly HashSet<Component> _others = [];

	/// <summary>Turn off how players move and look in other games for as long as this game decides about that.</summary>
	void HoldOthers()
	{
		bool moves = ZombiesMode.IsRunning, bodies = moves || SurvivorSystem.IsOn && !IsOutdone;
		bool held( Component x ) => x.GetType().Name switch { OtherMove => moves, OtherBody => bodies, _ => false };
		if ( bodies )
			foreach ( var other in Scene.GetAllComponents<PlayerController>().SelectMany( x => x.GetComponents<Component>() ).Where( held ).ToArray() )
			{
				other.Enabled = false;
				_others.Add( other );
			}
		foreach ( var other in _others.Where( x => !x.IsValid() || !held( x ) ).ToArray() )
		{
			_others.Remove( other );
			if ( other.IsValid() ) other.Enabled = true;
		}
	}

	void Attach()
	{
		if ( !Scene.IsEditor ) HoldOthers();
		if ( !IsOn || Scene.IsEditor || IsOutdone ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>().ToArray() ) Find( player );
	}

	/// <summary>Every computer has its own of these for each player, so nothing about them is saved or sent.</summary>
	static SprintMove Find( PlayerController player )
	{
		if ( player.GetComponent<SprintMove>( true ) is { } move ) return move;
		move = player.AddComponent<SprintMove>( false );
		move.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.Hidden;
		move.Enabled = true;
		return move;
	}

	/// <summary>Tell everyone else how a player stands.</summary>
	[Rpc.Broadcast]
	internal static void Share( PlayerController player, int stance )
	{
		if ( player.IsValid() && player.IsProxy && Rpc.Caller == player.Network.Owner ) Find( player ).Show( (Stance)stance );
	}
}
