namespace IWEngine.ModernWarfare2;

/// <summary>Lets players walk, crouch and crawl like in the game and look like its soldiers, when a server wants that.</summary>
[Hide]
public sealed class SoldierSystem : PlayerSystem<SoldierSystem, SoldierMove, SoldierBody>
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

	[ConVar( "mw2.death_animations", ConVarFlags.Saved, Help = "Soldiers die with the game's own animations instead of as ragdolls" )]
	public static bool DiesByClip { get; set; } = true;

	private protected override bool HasMatch => Match.IsRunning;
	private protected override bool MovesNow => IsMoving;
	private protected override bool LooksNow => IsLooking;

	internal static bool IsMoving => Match.IsRunning ? MovesInMatch : Moves;
	internal static bool IsLooking => Looks && (Match.IsRunning || Moves);

	public SoldierSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, -20, KeepUp, "Modern Warfare 2 soldiers" );
	}

	void KeepUp()
	{
		if ( Scene.IsEditor || !Networking.IsHost ) return;
		foreach ( var soldier in Scene.GetAllComponents<EnemySoldier>() ) soldier.StayAboveGround();
	}

	/// <summary>Tell everyone else how a player stands.</summary>
	[Rpc.Broadcast]
	internal static void Share( PlayerController player, int stance )
	{
		if ( player.IsValid() && player.IsProxy && Rpc.Caller == player.Network.Owner ) Find( player ).Show( (Stance)stance );
	}

	/// <summary>Tell everyone else that a player climbs over something.</summary>
	[Rpc.Broadcast]
	internal static void ShareVault( PlayerController player, int up, int over, float upTime, float overTime )
	{
		if ( player.IsValid() && player.IsProxy && Rpc.Caller == player.Network.Owner ) Find( player ).ShowVault( up, over, upTime, overTime );
	}

	/// <summary>Who a player looks like, or null when it's their own avatar.</summary>
	internal static SoldierKind Of( PlayerController player )
	{
		if ( !IsLooking || !player.IsValid() || Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { IsMounted: true, Soldiers: { Length: > 0 } there } ) return null;
		return Match.SoldierOf( player ) ?? there[0];
	}
}
