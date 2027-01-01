namespace IWEngine.CallOfDuty4;

// The classes that everyone can start as: the game's own five, and five that players put together by themselves
public sealed partial class Match
{
	enum KitPart { Gun, Extra, Side, SideExtra, Special, One, Two, Three }

	[ConVar( "cod4.my_class", ConVarFlags.Saved, Help = "The class you start as: 0 to 4 for the game's own and 5 to 9 for yours." )]
	public static int MyClass { get; set; }

	[Title( "Perks" ), Group( "Call of Duty 4" ), Order( -4 )]
	[ConVar( "cod4.perks", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, classes come with their perks." )]
	public static bool HasPerks { get; set; } = true;

	[Title( "Juggernaut, Martyrdom and Last Stand" ), Group( "Call of Duty 4" ), Order( -4 )]
	[ConVar( "cod4.tough_perks", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Whether anyone can use these three perks in matches. Without them nobody takes more bullets, drops a grenade when they die or goes on with a pistol." )]
	public static bool HasToughPerks { get; set; } = true;

	/// <summary>Whether the host lets nobody have a perk.</summary>
	static bool IsBanned( string perk ) => !HasPerks || !HasToughPerks && perk is Perks.Juggernaut or Perks.Martyrdom or Perks.LastStand;
	/// <summary>What is left of a class with the host's rules.</summary>
	static Kit Permitted( Kit kit ) => kit with { One = IsBanned( kit.One ) ? Kit.None : kit.One, Two = IsBanned( kit.Two ) ? Kit.None : kit.Two, Three = IsBanned( kit.Three ) ? Kit.None : kit.Three };

	[Title( "Everything Unlocked" ), Group( "Call of Duty 4" ), Order( -4 )]
	[ConVar( "cod4.unlock_everything", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Everyone can use every weapon, attachment and perk, whatever their level is. Levels go on as always." )]
	public static bool EverythingOpen { get; set; }

	/// <summary>How many classes the game has by itself.</summary>
	const int GameClasses = 5;

	static string ClassTitle( int number ) => number < GameClasses ? Words( $"CLASS_CLASS{number + 1}", $"Class {number + 1}" ) : Career.NameOf( number - GameClasses ) ?? Words( $"CLASS_CUSTOM{number - GameClasses + 1}", $"My Class {number - GameClasses + 1}" );
	static string LockOfClass( int number ) => number switch { 3 => "feature_demolitions", 4 => "feature_sniper", >= GameClasses => Ranks.ClassFeature, _ => null };
	static bool IsClassOpen( int number ) => LockOfClass( number ) is not { } feature || Career.IsOpen( feature );

	/// <summary>The class that this player starts as, which is the first one while the one they want can't be had yet.</summary>
	static int OpenClass => Math.Clamp( MyClass, 0, GameClasses + Career.OwnClasses - 1 ) is var number && IsClassOpen( number ) ? number : 0;
	static Kit KitAt( int number ) => number < GameClasses ? Kit.Standard( number ) : Career.ClassOf( number - GameClasses ).Allowed();
	static Kit MyKit => KitAt( OpenClass );

	/// <summary>The colours that someone's gun came with.</summary>
	internal int CamoOf( Guid who, string gun ) => Kits.TryGetValue( who, out var text ) && Kit.Read( text ) is var kit ? kit.MainGun == gun ? kit.Camo : kit.SideGun == gun ? kit.SideCamo : 0 : 0;

	static string TitleOfGun( string gun ) => Mount?.GetGun( $"{gun}_mp" )?.Title ?? gun;
	static string PictureOfGun( string gun ) => Mount?.GetGun( $"{gun}_mp" )?.Weapon.KillIcon;
	static string TitleOfExtra( string extra ) => extra switch
	{
		"reflex" => Words( "MPUI_RED_DOT_SIGHT", "Red Dot Sight" ),
		"silencer" => Words( "MPUI_SILENCER", "Silencer" ),
		"acog" => Words( "MPUI_ACOG_SCOPE", "ACOG Scope" ),
		"grip" => Words( "MPUI_GRIP", "Grip" ),
		"gl" => Words( "MPUI_GRENADE_LAUNCHER", "Grenade Launcher" ),
		_ when extra.StartsWith( "camo_" ) => Camo.All.FirstOrDefault( x => x.Id == extra )?.Title ?? extra,
		_ => Words( "MPUI_NONE", "None" )
	};
	static string PictureOfExtra( string extra ) => extra switch { "silencer" => "weapon_attachment_suppressor", "gl" => "weapon_attachment_m203", Kit.None => null, _ => $"weapon_attachment_{extra}" };
	static string TitleOfPerk( string perk ) => Perks.Get( perk )?.Title ?? Words( "MPUI_NONE", "None" );

	static Kit With( Kit kit, KitPart part, string value ) => (part switch
	{
		KitPart.Gun => kit with { Gun = value, Extra = Kit.None, Camo = 0 },
		KitPart.Extra => kit with { Extra = value },
		KitPart.Side => kit with { Side = value, SideExtra = Kit.None, SideCamo = 0 },
		KitPart.SideExtra => kit with { SideExtra = value },
		KitPart.Special => kit with { Special = value },
		KitPart.One => kit with { One = value },
		KitPart.Two => kit with { Two = value },
		_ => kit with { Three = value }
	}).Checked();

	/// <summary>Nobody changes in the middle of a life. What they pick waits for the next one.</summary>
	void TellLater()
	{
		if ( IsInLobby || Phase != MatchPhase.Play || Me is null || TextOf( MyKit ) == Kits.GetValueOrDefault( MyId ) ) return;
		_messages.RemoveAll( x => x.Text == LaterText );
		_messages.Add( (LaterText, KitGold, 0) );
	}

	const string LaterText = "Your class changes the next time you spawn";
	static string TextOf( Kit kit ) => Permitted( kit ).Text;

	void TakeClass( int number )
	{
		(MyClass, _nextTell) = (number, 0);
		TellLater();
		if ( IsInLobby ) Show( LobbyPage.Main );
		else CloseMenu();
	}

	void Change( Kit kit )
	{
		Career.SetClass( _kitNumber, kit );
		Career.Save( true );
		_nextTell = 0;
	}
}
