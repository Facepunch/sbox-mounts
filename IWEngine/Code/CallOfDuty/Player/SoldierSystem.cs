namespace IWEngine.CallOfDuty;

/// <summary>Lets players walk, crouch and crawl like in the game and look like its soldiers, when a server wants that.</summary>
[Hide]
public sealed class SoldierSystem : PlayerSystem<SoldierSystem, SoldierMove, SoldierBody>
{
	[Title( "Call of Duty Movement" ), Group( "Call of Duty" ), Order( -2 )]
	[ConVar( "cod.movement", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Walk, crouch, crawl and lean like in Call of Duty, also outside of its matches. There, hold Alt and go left or right to lean." )]
	public static bool Moves { get; set; }
	[Title( "Match Movement" ), Group( "Call of Duty" ), Order( -5 )]
	[ConVar( "cod.match_movement", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, walk, crouch, crawl and lean like in Call of Duty, with Q and E for leaning. Turn it off to move like in Sandbox." )]
	public static bool MovesInMatch { get; set; } = true;
	[Title( "Vaulting" ), Group( "Call of Duty" ), Order( -4 )]
	[ConVar( "cod.vaulting", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Climb onto ledges and over low walls with the jump key. The original game doesn't have this. Soldiers that fight by themselves only do it on maps that are loaded after this is turned on." )]
	public static bool Vaults { get; set; }
	[Title( "Call of Duty Player Models" ), Group( "Call of Duty" ), Order( -1 )]
	[ConVar( "cod.player_models", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, show players as the soldiers of Call of Duty, with their animations. Also outside of them together with Call of Duty Movement. Turn it off to keep everyone's own s&box avatar." )]
	public static bool Looks { get; set; } = true;

	[ConVar( "cod.death_animations", ConVarFlags.Saved, Help = "Soldiers die with the game's own animations instead of as ragdolls" )]
	public static bool DiesByClip { get; set; } = true;

	private protected override bool HasMatch => Match.IsRunning;
	private protected override bool MovesNow => IsMoving;
	private protected override bool LooksNow => IsLooking;

	internal static bool IsMoving => Match.IsRunning ? MovesInMatch : Moves;
	internal static bool IsLooking => Looks && (Match.IsRunning || Moves);

	public SoldierSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, -20, KeepUp, "Call of Duty soldiers" );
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

	/// <summary>Tell everyone else to which side a player leans.</summary>
	[Rpc.Broadcast( NetFlags.Unreliable )]
	internal static void ShareLean( PlayerController player, int side )
	{
		if ( player.IsValid() && player.IsProxy && Rpc.Caller == player.Network.Owner ) Find( player ).ShowLean( side );
	}

	/// <summary>Who a player looks like, or null when it's their own avatar.</summary>
	internal static SoldierKind Of( PlayerController player )
	{
		if ( !IsLooking || !player.IsValid() || Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { IsMounted: true, Soldiers: { Length: > 0 } there } ) return null;
		return Match.SoldierOf( player ) ?? there[0];
	}
}
