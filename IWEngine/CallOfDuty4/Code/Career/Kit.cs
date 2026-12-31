namespace ModernWarfare;

/// <summary>A class: everything that someone starts with. It goes to other players as plain text.</summary>
/// <param name="Gun">Names without what the game puts behind them for multiplayer.</param>
/// <param name="Camo">The colours of the gun, see <see cref="ModernWarfare.Camo"/>.</param>
sealed record Kit( string Gun, string Extra, string Side, string SideExtra, string Special, string One, string Two, string Three, int Camo = 0, int SideCamo = 0 )
{
	public const string None = "none";
	const string NoPerk = "specialty_null", Grip = "grip", Launcher = "gl", Smoke = "smoke_grenade", Flash = "flash_grenade";
	const int Row = 200, Rows = 10;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	public static string[] Guns => GunKind.Choices.Select( x => x[..^3] ).ToArray();
	public static string[] Pistols => ["beretta", "usp", "colt45", "deserteagle", "deserteaglegold"];
	public static string[] Grenades => [Flash, "concussion_grenade", Smoke];
	internal static string[] AllExtras => ["reflex", "silencer", "acog", Grip, Launcher];

	internal static string FullName( string gun, string extra ) => extra == None ? $"{gun}_mp" : $"{gun}_{extra}_mp";
	public string MainGun => FullName( Gun, Extra );
	public string SideGun => FullName( Side, SideExtra );
	public string SpecialGun => $"{Special}_mp";
	public string[] Perks => [One, Two, Three];
	public string Text => string.Join( ',', Gun, Extra, Side, SideExtra, Special, One, Two, Three, Camo, SideCamo );

	/// <summary>One name for all that is on a gun.</summary>
	internal static string Join( params IEnumerable<string> extras ) => AllExtras.Where( extras.Contains ).ToArray() is { Length: > 0 } some ? string.Join( '_', some ) : None;
	/// <summary>What is on a gun, one by one.</summary>
	internal static string[] ExtraList( string extra ) => extra is null or None ? [] : extra.Split( '_' );
	/// <summary>Whether two attachments can be on a gun together: there's one place for a sight, and one below the barrel.</summary>
	internal static bool Fits( string one, string other ) => one != other && !(one is "reflex" or "acog" && other is "reflex" or "acog") && !(TakesPerk( one ) && TakesPerk( other ));

	/// <summary>The name of a gun without its attachments, and those.</summary>
	internal static (string Gun, string Extra) Split( string name )
	{
		var plain = name?.EndsWith( "_mp" ) == true ? name[..^3] : name ?? "";
		var gun = plain;
		while ( AllExtras.FirstOrDefault( x => gun.EndsWith( $"_{x}" ) ) is { } extra ) gun = gun[..^(extra.Length + 1)];
		return gun != plain && Mount?.GetGun( FullName( gun, None ) ) is not null ? (gun, plain[(gun.Length + 1)..]) : (plain, None);
	}

	/// <summary>What fits on a gun.</summary>
	public static string[] ExtrasOf( string gun ) => [None, .. AllExtras.Where( x => Mount?.GetGun( FullName( gun, x ) ) is not null )];
	/// <summary>The game wants the first slot for these.</summary>
	public static bool TakesPerk( string extra ) => extra is Grip or Launcher;

	public static Kit Read( string text ) => text?.Split( ',' ) is { Length: 8 or 10 } x ? new Kit( x[0], x[1], x[2], x[3], x[4], x[5], x[6], x[7], x.ElementAtOrDefault( 8 ).ToInt(), x.ElementAtOrDefault( 9 ).ToInt() ).Checked() : Standard( 0 );

	/// <summary>The game's own classes: assault, special operations, heavy gunner, demolitions and sniper.</summary>
	public static Kit Standard( int number )
	{
		var table = Mount?.TableOf( "mp/classtable.csv" ) ?? [];
		string at( int cell, string otherwise ) => table.FirstOrDefault( x => x.Length > 4 && x[1] == (Row + number * Rows + cell).ToString() )?[4] is { Length: > 0 } found ? found : otherwise;
		return new Kit( at( 1, "m16" ), at( 2, None ), at( 3, "beretta" ), at( 4, None ), at( 8, Flash ), at( 5, None ), at( 6, None ), at( 7, None ) ).Checked();
	}

	/// <summary>The same with only what the player can have by now.</summary>
	public Kit Allowed()
	{
		bool gun = Career.IsOpen( Gun ), side = Career.IsOpen( Side );
		int camo( bool open, string gun, int number ) => open && number > 0 && ModernWarfare.Camo.Get( number ) is { } found && Career.IsOpen( gun, found.Id ) ? number : 0;
		string perk( string id ) => id == None || Career.IsOpen( ModernWarfare.Perks.LockOf( id ) ) ? id : None;
		return (this with
		{
			Gun = gun ? Gun : "m16",
			Extra = gun && Career.IsOpen( Gun, Extra ) ? Extra : None,
			Side = side ? Side : "beretta",
			SideExtra = side && Career.IsOpen( Side, SideExtra ) ? SideExtra : None,
			One = perk( One ),
			Two = perk( Two ),
			Three = perk( Three ),
			Camo = camo( gun, Gun, Camo ),
			SideCamo = camo( side, Side, SideCamo )
		}).Checked();
	}

	static int CamoOf( string gun, int camo ) => Mount?.GetGun( $"{gun}_mp" )?.HasCamo( camo ) == true ? camo : 0;

	/// <summary>The same without anything that the game wouldn't allow.</summary>
	public Kit Checked()
	{
		string perk( string id, int slot ) => ModernWarfare.Perks.Get( id ) is { Works: true } found && found.Slot == slot ? id : None;
		var gun = Guns.Contains( Gun ) ? Gun : "m16";
		var (one, two, three) = (perk( One, 1 ), perk( Two, 2 ), perk( Three, 3 ));
		var side = Pistols.Contains( Side ) || two == ModernWarfare.Perks.Overkill && Guns.Contains( Side ) && Side != gun ? Side : "beretta";
		var extra = ExtrasOf( gun ).Contains( Extra ) ? Extra : None;
		var sideExtra = ExtrasOf( side ).Contains( SideExtra ) ? SideExtra : None;
		if ( TakesPerk( extra ) || TakesPerk( sideExtra ) ) one = None;
		var special = Grenades.Contains( Special ) ? Special : Flash;
		if ( special == Smoke && one == ModernWarfare.Perks.Specials ) special = Flash;
		return new( gun, extra, side, sideExtra, special, one, two, three, CamoOf( gun, Camo ), CamoOf( side, SideCamo ) );
	}
}
