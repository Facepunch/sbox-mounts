using System;

namespace FromSoftware;

/// <summary>
/// What models are called. Files only have numbers, but the game's own tables say which of them each weapon and piece of
/// armor uses. Characters have no names anywhere, except for bosses, so there is a list of those.
/// </summary>
sealed class Names
{
	const string Tables = "param/GameParam/GameParam.parambnd.dcx", Texts = "msg/ENGLISH/item.msgbnd.dcx";

	/// <summary>From here on, armor is what someone wears who wears nothing.</summary>
	const int Naked = 900000;

	readonly Dictionary<string, string> paths = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<int, ushort> parts = [];

	public static Names Read( GameMount host, MountContext context )
	{
		var result = new Names();
		foreach ( var (character, name) in characters ) result.paths[$"chr/{character}"] = $"characters/{name}";
		try
		{
			using var tables = host.OpenArchive( Tables );
			foreach ( var (id, at) in Rows( tables, "NpcParam.param", 336 ) ) result.parts[id] = tables.UInt16( at + 326 );

			using var texts = host.OpenArchive( Texts );
			var taken = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

			// Upgraded versions follow each item, and the lowest numbers of armor are hair
			var weapons = ReadText( texts, "Weapon_name_.fmg" );
			foreach ( var (id, at) in Rows( tables, "EquipParamWeapon.param", 272 ).Where( x => x.Id % 1000 == 0 ) )
				Add( "WP", 0, tables.UInt16( at + 184 ), "weapons", weapons.GetValueOrDefault( id ) );

			var armor = ReadText( texts, "Armor_name_.fmg" );
			foreach ( var (id, at) in Rows( tables, "EquipParamProtector.param", 232 ).Where( x => x.Id % 1000 == 0 && x.Id is >= 10000 and < Naked ) )
			{
				var (kind, folder) = (id / 1000 % 10) switch { 0 => ("HD", "head"), 1 => ("BD", "body"), 2 => ("AM", "arms"), 3 => ("LG", "legs"), _ => (null, null) };
				if ( kind is not null ) Add( kind, tables.Byte( at + 209 ), tables.UInt16( at + 160 ), $"armor/{folder}", armor.GetValueOrDefault( id ) );
			}

			void Add( string kind, int gender, int number, string folder, string name )
			{
				if ( string.IsNullOrWhiteSpace( name ) || FileName( name ) is not { Length: > 0 } title ) return;

				// Models are for anyone (A), or come in a version for men and one for women
				foreach ( var version in gender switch { 0 => "AM", 2 => "FA", _ => "MA" } )
				{
					var source = $"parts/{kind}_{version}_{number:0000}";
					if ( !host.HasFile( $"{source}.partsbnd.dcx" ) ) continue;
					if ( !result.paths.ContainsKey( source ) && taken.Add( $"{folder}/{title}" ) ) result.paths[source] = $"{folder}/{title}";
					return;
				}
			}
		}
		catch ( Exception e )
		{
			context.AddError( $"Failed to read the names of items: {e.Message}" );
		}

		return result;
	}

	/// <summary>The path for a model from the file it is in, without its extension. What has no name keeps that of the file.</summary>
	public string PathOf( string source ) => paths.GetValueOrDefault( source, source );

	/// <summary>
	/// A bit for each optional part of a character, such as the helmets and weapons that only some of its kind have. Those of the first
	/// of its kind are used, as otherwise it would have all of them at once.
	/// </summary>
	public ulong PartsOf( string character )
	{
		// Entries start with the number of the character. Variations without one use those of their family
		if ( !int.TryParse( character.AsSpan( 1 ), out var number ) || number == 0 ) return ~0ul;
		var own = parts.Keys.Where( x => x / 100 == number ).Order().Take( 1 ).Concat( parts.Keys.Where( x => x / 1000 == number / 10 ).Order().Take( 1 ) ).ToArray();
		return own.Length > 0 ? parts[own[0]] : ~0ul;
	}

	static Dictionary<int, string> ReadText( ArchiveData data, string name )
	{
		var file = Bnd3.Read( data ).First( x => x.Name.EndsWith( name, StringComparison.OrdinalIgnoreCase ) );
		using var text = ArchiveData.Open( new MemoryStream( data.Slice( file.Offset, file.Size ).ToArray() ) );
		return Fmg.Read( text );
	}

	/// <summary>The rows of one of the game's tables, with at least <paramref name="size"/> bytes each.</summary>
	static List<(int Id, long At)> Rows( ArchiveData data, string name, int size )
	{
		var file = Bnd3.Read( data ).First( x => x.Name.EndsWith( name, StringComparison.OrdinalIgnoreCase ) );
		var rows = new List<(int, long)>();
		int count = data.UInt16( file.Offset + 0x0A );
		for ( var i = 0; i < count; i++ )
		{
			var entry = file.Offset + 0x30 + i * 12L;
			var at = file.Offset + data.UInt32( entry + 4 );
			data.Slice( at, size );
			rows.Add( (data.Int32( entry ), at) );
		}

		return rows;
	}

	static string FileName( string title ) => new string( [.. title.ToLowerInvariant().Replace( ' ', '_' ).Where( x => char.IsAsciiLetterOrDigit( x ) || x is '_' or '-' )] ).Trim( '_' );

	static readonly Dictionary<string, string> characters = new( new Dictionary<string, string>
	{
		["c0000"] = "Human",
		["c1200"] = "Undead Rat",
		["c1201"] = "Small Undead Rat",
		["c1202"] = "Giant Undead Rat",
		["c1203"] = "Snow Rat",
		["c2060"] = "Infested Ghoul",
		["c2230"] = "Stray Demon",
		["c2231"] = "Demon Firesage",
		["c2232"] = "Asylum Demon",
		["c2240"] = "Capra Demon",
		["c2250"] = "Taurus Demon",
		["c2260"] = "Batwing Demon",
		["c2270"] = "Mushroom Parent",
		["c2280"] = "Mushroom Child",
		["c2300"] = "Titanite Demon",
		["c2310"] = "Crow Demon",
		["c2320"] = "Iron Golem",
		["c2330"] = "Demonic Foliage",
		["c2360"] = "Executioner Smough",
		["c2370"] = "Channeler",
		["c2380"] = "Giant Stone Knight",
		["c2390"] = "Darkwraith",
		["c2400"] = "Painting Guardian",
		["c2410"] = "Silver Knight",
		["c2430"] = "Demonic Statue",
		["c2500"] = "Hollow",
		["c2510"] = "Unarmed Hollow",
		["c2520"] = "Hollow Thief",
		["c2530"] = "Hollow Assassin",
		["c2540"] = "Hollow Warrior",
		["c2550"] = "Hollow Soldier",
		["c2560"] = "Balder Knight",
		["c2570"] = "Berenike Knight",
		["c2640"] = "Andre of Astora",
		["c2650"] = "Necromancer",
		["c2660"] = "Butcher",
		["c2670"] = "Ghost",
		["c2680"] = "Banshee",
		["c2690"] = "Man-Serpent Soldier",
		["c2700"] = "Man-Serpent Mage",
		["c2710"] = "Crystal Golem",
		["c2711"] = "Golden Crystal Golem",
		["c2730"] = "Crossbreed Priscilla",
		["c2750"] = "Fire Keeper",
		["c2780"] = "Mimic",
		["c2790"] = "Black Knight",
		["c2792"] = "Black Knight with Greatsword",
		["c2793"] = "Black Knight with Halberd",
		["c2794"] = "Black Knight with Greataxe",
		["c2800"] = "Undead Crystal Soldier",
		["c2810"] = "Infested Barbarian",
		["c2840"] = "Engorged Hollow",
		["c2860"] = "Giant",
		["c2870"] = "Giant Sentinel",
		["c2900"] = "Skeleton",
		["c2910"] = "Giant Skeleton",
		["c2930"] = "Bonewheel Skeleton",
		["c2940"] = "Skeleton Baby",
		["c2950"] = "Skeleton Beast",
		["c2960"] = "Bone Tower",
		["c3090"] = "Mosquito",
		["c3200"] = "Slime",
		["c3210"] = "Egg Carrier",
		["c3220"] = "Parasite",
		["c3230"] = "Moonlight Butterfly",
		["c3240"] = "Chaos Eater",
		["c3250"] = "Man-Eater Shell",
		["c3270"] = "Basilisk",
		["c3300"] = "Crystal Lizard",
		["c3320"] = "Pinwheel",
		["c3330"] = "Pisaca",
		["c3340"] = "Undead Attack Dog",
		["c3341"] = "Flaming Attack Dog",
		["c3350"] = "Living Tree",
		["c3370"] = "Tree Lizard",
		["c3380"] = "Giant Leech",
		["c3390"] = "Burrowing Rockworm",
		["c3400"] = "Vile Maggot",
		["c3410"] = "Frog-Ray",
		["c3420"] = "Undead Dragon",
		["c3421"] = "Undead Dragon Legs",
		["c3430"] = "Hellkite Dragon",
		["c3450"] = "Everlasting Dragon",
		["c3460"] = "Armored Tusk",
		["c3461"] = "Reinforced Tusk",
		["c3470"] = "Lesser Sanctuary Guardian",
		["c3471"] = "Sanctuary Guardian",
		["c3480"] = "Chaos Bug",
		["c3490"] = "Vagrant",
		["c3491"] = "Evil Vagrant",
		["c3500"] = "Mass of Souls",
		["c3510"] = "Snuggly",
		["c3520"] = "Drake",
		["c3530"] = "Black Hydra",
		["c4090"] = "Marvelous Chester",
		["c4100"] = "Knight Artorias",
		["c4110"] = "Hawkeye Gough",
		["c4120"] = "Stone Guardian",
		["c4130"] = "Scarecrow",
		["c4140"] = "Elizabeth",
		["c4150"] = "Bloathead",
		["c4160"] = "Bloathead Sorcerer",
		["c4180"] = "Chained Prisoner",
		["c4500"] = "Manus, Father of the Abyss",
		["c4510"] = "Black Dragon Kalameet",
		["c4520"] = "Young Sif",
		["c4531"] = "White Alvina",
		["c5200"] = "Centipede Demon",
		["c5210"] = "Great Grey Wolf Sif",
		["c5220"] = "Gravelord Nito",
		["c5250"] = "Ceaseless Discharge",
		["c5260"] = "Gaping Dragon",
		["c5270"] = "Dragon Slayer Ornstein",
		["c5271"] = "Super Ornstein",
		["c5280"] = "Chaos Witch Quelaag",
		["c5290"] = "Seath the Scaleless",
		["c5310"] = "Gwynevere",
		["c5320"] = "Dark Sun Gwyndolin",
		["c5330"] = "Kingseeker Frampt",
		["c5340"] = "The Fair Lady",
		["c5350"] = "Bell Gargoyle",
		["c5351"] = "Anor Londo Gargoyle",
		["c5360"] = "Great Feline",
		["c5361"] = "Alvina of the Darkroot Wood",
		["c5370"] = "Gwyn, Lord of Cinder",
		["c5390"] = "Four Kings",
	}.Select( x => KeyValuePair.Create( x.Key, FileName( x.Value ) ) ) );
}
