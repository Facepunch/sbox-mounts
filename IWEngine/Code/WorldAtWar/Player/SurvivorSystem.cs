namespace IWEngine.WorldAtWar;

/// <summary>Shows players as people from the game, when a server wants that.</summary>
[Hide]
public sealed class SurvivorSystem : GameObjectSystem<SurvivorSystem>
{
	[Title( "World at War Player Models" ), Group( "World at War" ), Order( -1 )]
	[ConVar( "waw.player_models", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Zombies Mode, show players as the characters of World at War, with their animations. Also outside of it together with World at War Movement. Turn it off to keep everyone's own s&box avatar." )]
	public static bool Enabled { get; set; } = true;

	[ConVar( "waw.character", ConVarFlags.Saved, Help = "Who you are in World at War: Original (dealt out like in the game), Dempsey, Nikolai, Takeo, Richtofen, Marine1, Marine2, Marine3 or Marine4." )]
	public static Survivor MyCharacter { get; set; } = Survivor.Original;

	internal static bool IsOn => Enabled && (ZombiesMode.IsRunning || SprintSystem.Enabled);

	public SurvivorSystem( Scene scene ) : base( scene ) => Listen( Stage.StartFixedUpdate, 0, Attach, "World at War players" );

	void Attach()
	{
		if ( !IsOn || Scene.IsEditor || Application.IsDedicatedServer || SprintSystem.IsOutdone ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>().ToArray() )
			if ( player.GetComponent<SurvivorBody>( true ) is null ) player.AddComponent<SurvivorBody>().Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.Hidden;
	}

	/// <summary>Who a player looks like, or null when it's their own avatar.</summary>
	internal static SurvivorKind Of( PlayerController player )
	{
		if ( !IsOn || !player.IsValid() || Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { IsMounted: true, Survivors: { Count: > 0 } there } ) return null;
		var who = ZombiesMode.Current?.CharacterOf( player ) ?? Survivor.Dempsey;
		return SurvivorKind.Find( there.Contains( who ) ? who : there.First() );
	}
}
