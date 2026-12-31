namespace ModernWarfareTwo;

/// <summary>A class: everything that someone starts with. It goes to other players as plain text.</summary>
/// <param name="Gun">Names without what the game puts behind them for multiplayer.</param>
/// <param name="Extra">What is on the gun, in the order of the alphabet with a line between, or none.</param>
/// <param name="Gear">What goes with the key for lethal things, see <see cref="PerkSlot.Gear"/>.</param>
/// <param name="Special">The other grenade.</param>
/// <param name="Death">What helps after dying too often. In what the host keeps it's only there while it does.</param>
/// <param name="Pros">What perks have turned into, with a plus between, or none.</param>
/// <param name="Streaks">The killstreaks, with a plus between, or none.</param>
sealed record Kit( string Gun, string Extra, string Side, string SideExtra, string Gear, string Special, string One, string Two, string Three, string Death, int Camo = 0, string Pros = Kit.None, string Streaks = Kit.None )
{
	public const string None = "none";
	/// <summary>Where the game's table has what the player's own classes are at first.</summary>
	public const int FirstOwn = 5;
	const string Smoke = "smoke_grenade", Flash = "flash_grenade", Concussion = "concussion_grenade", FirstGun = "m4", FirstSide = "usp";
	const int Parts = 13;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	static string Plain( string name ) => name?.EndsWith( "_mp" ) == true ? name[..^3] : name ?? "";
	public static string[] Guns => GunKind.Choices.Select( Plain ).ToArray();
	public static string[] Sides => GunKind.SideChoices.Select( Plain ).ToArray();
	public static string[] Grenades => [Flash, Concussion, Smoke];

	internal static string FullName( string gun, string extra ) => extra == None ? $"{gun}_mp" : $"{gun}_{extra}_mp";
	public string MainGun => FullName( Gun, Extra );
	public string SideGun => FullName( Side, SideExtra );
	public string SpecialGun => $"{Special}_mp";
	public string[] Perks => [One, Two, Three];
	public string[] StreakList => ListOf( Streaks, '+' );
	public string Text => string.Join( ',', Gun, Extra, Side, SideExtra, Gear, Special, One, Two, Three, Death, Camo, Pros, Streaks );

	static string[] ListOf( string text, char gap ) => text is null or None or "" ? [] : text.Split( gap );
	/// <summary>One name for all that is on a gun, as the game has it.</summary>
	internal static string Join( params IEnumerable<string> extras ) => extras.Where( x => x is not (None or null or "") ).Distinct().OrderBy( x => x, StringComparer.Ordinal ).ToArray() is { Length: > 0 } some ? string.Join( '_', some ) : None;
	/// <summary>What is on a gun, one by one.</summary>
	internal static string[] ExtraList( string extra ) => ListOf( extra, '_' );

	/// <summary>The name of a gun without its attachments, and those.</summary>
	internal static (string Gun, string Extra) Split( string name )
	{
		var plain = Plain( name );
		return plain.IndexOf( '_' ) is > 0 and var cut && Guns.Concat( Sides ).Contains( plain[..cut] ) ? (plain[..cut], plain[(cut + 1)..]) : (plain, None);
	}

	/// <summary>What there's one place for: a sight, and something below the barrel or in the other hand.</summary>
	static string[] Sights => ["reflex", "eotech", "acog", "thermal"];
	static string[] Holds => ["gl", "shotgun", "grip", "tactical", "akimbo"];
	internal static bool IsShaping( string extra ) => Sights.Contains( extra ) || Holds.Contains( extra );
	/// <summary>Whether two attachments can be on a gun together, though the game might not allow it.</summary>
	internal static bool Fits( string one, string other )
	{
		bool isPair( string x, string y ) => x == "akimbo" && (Sights.Contains( y ) || y == "heartbeat");
		return one != other && !(Sights.Contains( one ) && Sights.Contains( other )) && !(Holds.Contains( one ) && Holds.Contains( other )) && !isPair( one, other ) && !isPair( other, one );
	}

	/// <summary>What fits on a gun by itself, in the order of the game's table.</summary>
	public static string[] ExtrasOf( string gun ) => [None, .. (Mount?.TableOf( "mp/statstable.csv" )?.FirstOrDefault( x => x.Length > 11 && x[4] == gun )?.Skip( 11 ).Take( 10 ) ?? []).Where( x => x != "" && Mount.GetOwnGun( FullName( gun, x ) ) is not null )];
	/// <summary>What fits on it besides something else.</summary>
	public static string[] ExtrasWith( string gun, string other ) => other == None ? [None] : [None, .. ExtrasOf( gun ).Where( x => x != None && x != other && Mount?.GetOwnGun( FullName( gun, Join( x, other ) ) ) is not null )];

	public static Kit Read( string text ) => text?.Split( ',' ) is { Length: Parts } x ? new Kit( x[0], x[1], x[2], x[3], x[4], x[5], x[6], x[7], x[8], x[9], x[10].ToInt(), x[11], x[12] ).Checked() : Standard( 0 );

	/// <summary>The game's own classes, and after them what the player's own are at first.</summary>
	public static Kit Standard( int number )
	{
		var table = Mount?.TableOf( "mp/classtable.csv" ) ?? [];
		string at( string row, string otherwise ) => table.FirstOrDefault( x => x.Length > number + 1 && x[0] == $"loadout{row}" )?[number + 1] is { Length: > 0 } found ? found : otherwise;
		return new Kit( at( "Primary", FirstGun ), Join( at( "PrimaryAttachment", None ), at( "PrimaryAttachment2", None ) ), at( "Secondary", FirstSide ), Join( at( "SecondaryAttachment", None ), at( "SecondaryAttachment2", None ) ),
			at( "Equipment", GunKind.Frag ), at( "OffHand", Flash ), at( "Perk1", None ), at( "Perk2", None ), at( "Perk3", None ), at( "DeathStreak", None ) ).Checked();
	}

	/// <summary>The same with only what the player can have by now, and what their perks have turned into.</summary>
	public Kit Allowed()
	{
		static string some( string gun, string extra ) => Join( ExtraList( extra ).Where( x => Career.IsOpen( gun, x ) ) );
		static string perk( string id, string otherwise ) => id == None || Career.IsOpen( id ) ? id : otherwise;
		var kit = this with { Gun = Career.IsOpen( Gun ) ? Gun : FirstGun, Side = Career.IsOpen( Side ) ? Side : FirstSide, Gear = perk( Gear, GunKind.Frag ), One = perk( One, ModernWarfareTwo.Perks.SleightOfHand ), Two = perk( Two, ModernWarfareTwo.Perks.StoppingPower ), Three = perk( Three, ModernWarfareTwo.Perks.SteadyAim ), Death = perk( Death, ModernWarfareTwo.Perks.Copycat ) };
		return (kit with { Extra = kit.Gun == Gun ? some( Gun, Extra ) : None, SideExtra = kit.Side == Side ? some( Side, SideExtra ) : None, Camo = kit.Gun == Gun && ModernWarfareTwo.Camo.Get( Camo ) is { } camo && Career.IsOpen( Gun, camo.Id ) ? Camo : 0 }).WithPros().Checked();
	}

	/// <summary>What the player's own perks have turned into goes with every class, and so do their killstreaks.</summary>
	public Kit WithPros()
	{
		var pros = Perks.Select( x => ModernWarfareTwo.Perks.Get( x )?.Pro ).Where( x => x is not null && Career.IsOpen( x ) ).ToArray();
		return this with { Pros = pros.Length > 0 ? string.Join( '+', pros ) : None, Streaks = Career.Streaks is { Length: > 0 } streaks ? string.Join( '+', streaks ) : None };
	}

	/// <summary>The same without anything that the game wouldn't allow.</summary>
	public Kit Checked()
	{
		string perk( string id, PerkSlot slot ) => ModernWarfareTwo.Perks.Get( id )?.Slot == slot ? id : None;
		var (one, two, three) = (perk( One, PerkSlot.One ), perk( Two, PerkSlot.Two ), perk( Three, PerkSlot.Three ));
		var pros = ListOf( Pros, '+' ).Intersect( new[] { one, two, three }.Select( x => ModernWarfareTwo.Perks.Get( x )?.Pro ).Where( x => x is not null ) ).ToArray();
		bool bling = one == ModernWarfareTwo.Perks.Bling;
		var (gun, side) = (Guns.Contains( Gun ) ? Gun : FirstGun, Sides.Contains( Side ) ? Side : FirstSide);
		static string fits( string gun, string extra, int most )
		{
			var some = ExtraList( extra ).Where( x => ExtrasOf( gun ).Contains( x ) ).Take( most ).ToArray();
			return some.Length > 1 && !ExtrasWith( gun, some[0] ).Contains( some[1] ) ? some[0] : Join( some );
		}
		var streaks = ListOf( Streaks, '+' ).Select( Streak.Get ).Where( x => x is not null ).DistinctBy( x => x.Kills ).OrderBy( x => x.Kills ).Take( Streak.Slots ).Select( x => x.Id ).ToArray();
		return new( gun, fits( gun, Extra, bling ? 2 : 1 ), side, fits( side, SideExtra, bling && pros.Contains( ModernWarfareTwo.Perks.SecondBling ) ? 2 : 1 ), ModernWarfareTwo.Perks.Get( Gear )?.Slot == PerkSlot.Gear ? Gear : GunKind.Frag, Grenades.Contains( Special ) ? Special : Flash,
			one, two, three, perk( Death, PerkSlot.Death ), Camo > 0 && Mount?.GetGun( $"{gun}_mp" )?.HasCamo( Camo ) == true ? Camo : 0, pros.Length > 0 ? string.Join( '+', pros ) : None, streaks.Length > 0 ? string.Join( '+', streaks ) : None );
	}
}
