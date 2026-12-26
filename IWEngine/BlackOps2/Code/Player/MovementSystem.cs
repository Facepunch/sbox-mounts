namespace BlackOps2;

/// <summary>Lets players run, crouch, crawl and dive like in the game, when a server wants that.</summary>
[Hide]
public sealed class MovementSystem : GameObjectSystem<MovementSystem>
{
	// Sandbox makes a settings page, under Utilities, for each group of settings with these flags
	[Title( "Black Ops II Movement" ), Group( "Black Ops II" ), Order( 0 )]
	[ConVar( "bo2.movement", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Sprint, crouch, crawl and dolphin dive at the speeds of Black Ops II." )]
	public static bool Enabled { get; set; }
	/// <summary>Rounds with the original rules bring it along.</summary>
	internal static bool IsOn => Enabled || ZombiesMode.Restricts;

	[Title( "Unlimited Sprint" ), Group( "Black Ops II" ), Order( 1 )]
	[ConVar( "bo2.unlimited_sprint", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Never get tired from sprinting. Needs Black Ops II Movement." )]
	public static bool UnlimitedSprint { get; set; }

	[Title( "Character" ), Group( "Black Ops II" ), Order( 2 )]
	[ConVar( "bo2.character", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Who players are, with the poses of Black Ops II. Needs Black Ops II Movement. For just yourself, use bo2.my_character in the console." )]
	public static Soldier Character { get; set; } = Soldier.Misty;

	[ConVar( "bo2.my_character", ConVarFlags.Saved, Help = "Who you are, whatever the server's own choice is: Misty, Dempsey, Avatar, ..." )]
	public static string MyCharacter { get; set; } = "";

	public MovementSystem( Scene scene ) : base( scene ) => Listen( Stage.StartFixedUpdate, 0, Attach, "Black Ops II movement" );

	void Attach()
	{
		if ( !IsOn || Scene.IsEditor ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			Find( player );
			if ( player.GetComponent<SoldierBody>( true ) is null ) player.AddComponent<SoldierBody>().Flags |= Unsaved;
		}
	}

	const ComponentFlags Unsaved = ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.Hidden;

	/// <summary>Every computer has its own of these for each player, so nothing about them is saved or sent.</summary>
	static SoldierMove Find( PlayerController player )
	{
		if ( player.GetComponent<SoldierMove>( true ) is { } move ) return move;
		move = player.AddComponent<SoldierMove>( false );
		move.Flags |= Unsaved;
		move.Enabled = true;
		return move;
	}

	/// <summary>Tell everyone else how a player stands.</summary>
	[Rpc.Broadcast]
	internal static void Share( PlayerController player, int stance )
	{
		if ( IsOthers( player ) ) Find( player ).Show( (Stance)stance );
	}

	/// <summary>Let everyone else hear a player.</summary>
	[Rpc.Broadcast( NetFlags.Unreliable )]
	internal static void ShareSound( PlayerController player, string sound )
	{
		if ( IsOthers( player ) ) (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds?.Play( sound, player.GameObject, Vector3.Zero );
	}

	/// <summary>Tell the others who a player wants to be, whatever the server says.</summary>
	[Rpc.Broadcast]
	public static void ShareCharacter( PlayerController player, string character )
	{
		if ( IsOthers( player ) && player.GetComponent<SoldierBody>() is { } body ) body.Wish = character;
	}

	static bool IsOthers( PlayerController player ) => player.IsValid() && player.IsProxy && Rpc.Caller == player.Network.Owner;
}
