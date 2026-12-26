namespace ModernWarfareTwo;

/// <summary>Lets players walk, crouch and crawl like in the game and look like its soldiers, when a server wants that.</summary>
[Hide]
public sealed class SoldierSystem : GameObjectSystem<SoldierSystem>
{
	[Title( "Modern Warfare 2 Movement" ), Group( "Modern Warfare 2" ), Order( -2 )]
	[ConVar( "mw2.movement", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Walk, crouch and crawl like in Modern Warfare 2, also outside of its matches." )]
	public static bool Moves { get; set; }
	[Title( "Match Movement" ), Group( "Modern Warfare 2" ), Order( -5 )]
	[ConVar( "mw2.match_movement", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, walk, crouch and crawl like in Modern Warfare 2. Turn it off to move like in Sandbox." )]
	public static bool MovesInMatch { get; set; } = true;
	[Title( "Modern Warfare 2 Player Models" ), Group( "Modern Warfare 2" ), Order( -1 )]
	[ConVar( "mw2.player_models", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, show players as the soldiers of Modern Warfare 2, with their animations. Also outside of them together with Modern Warfare 2 Movement. Turn it off to keep everyone's own s&box avatar." )]
	public static bool Looks { get; set; } = true;

	internal static bool IsMoving => Match.IsRunning ? MovesInMatch : Moves;
	internal static bool IsLooking => Looks && (Match.IsRunning || Moves);

	public SoldierSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.StartFixedUpdate, 0, Attach, "Modern Warfare 2 players" );
		Listen( Stage.FinishUpdate, -20, KeepUp, "Modern Warfare 2 soldiers" );
	}

	void KeepUp()
	{
		if ( Scene.IsEditor || !Networking.IsHost ) return;
		foreach ( var soldier in Scene.GetAllComponents<EnemySoldier>() ) soldier.StayAboveGround();
	}

	/// <summary>The same things in the mounts of other games, which would otherwise take over from Sandbox's own.</summary>
	static string[] OtherMoves => ["SoldierMove", "SprintMove"];
	static string[] OtherBodies => ["SoldierBody", "SurvivorBody"];
	readonly HashSet<Component> _others = [];

	/// <summary>Turn off how players move and look in other games for as long as this one decides about that.</summary>
	void HoldOthers()
	{
		bool moves = Match.IsRunning, bodies = moves || IsLooking;
		bool held( Component x ) => x is not (SoldierMove or SoldierBody) && (moves && OtherMoves.Contains( x.GetType().Name ) || bodies && OtherBodies.Contains( x.GetType().Name ));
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
		if ( Scene.IsEditor ) return;
		HoldOthers();
		if ( IsMoving )
			foreach ( var player in Scene.GetAllComponents<PlayerController>().ToArray() ) Find( player );
		if ( !IsLooking || Application.IsDedicatedServer ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>().ToArray() )
			if ( player.GetComponent<SoldierBody>( true ) is null ) player.AddComponent<SoldierBody>().Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.Hidden;
	}

	/// <summary>Every computer has its own of these for each player, so nothing about them is saved or sent.</summary>
	static SoldierMove Find( PlayerController player )
	{
		if ( player.GetComponent<SoldierMove>( true ) is { } move ) return move;
		move = player.AddComponent<SoldierMove>( false );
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

	/// <summary>Who a player looks like, or null when it's their own avatar.</summary>
	internal static SoldierKind Of( PlayerController player )
	{
		if ( !IsLooking || !player.IsValid() || Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { IsMounted: true, Soldiers: { Length: > 0 } there } ) return null;
		return Match.SoldierOf( player ) ?? there[0];
	}
}
