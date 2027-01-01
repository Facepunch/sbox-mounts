using System;
using System.Collections.Generic;
using System.Linq;

namespace Prey;

/// <summary>What one of the spawn menu's entries makes: someone in particular, or anyone of the crew that it suits.</summary>
internal sealed record PersonRole( string Id, string Title, params string[] Files )
{
	/// <summary>Anyone who does this aboard, when nobody is named.</summary>
	public string Group { get; init; }
	public bool Armed { get; init; }

	/// <summary>A Telepath has got into their head, and wherever it is, it isn't letting go.</summary>
	public bool Controlled { get; init; }

	/// <summary>Out for the player, as those with a job to do are.</summary>
	public bool Foe { get; init; }

	/// <summary>Those it may be.</summary>
	public PersonKind[] Of( PersonKind[] people )
	{
		if ( Files.Length > 0 )
			return people.Where( x => Files.Contains( x.Id ) ).ToArray();
		var named = All.SelectMany( x => x.Files ).ToHashSet();
		return people.Where( x => x.Whole && !named.Contains( x.Id ) && x.Group is not ("Main" or "Player" or "CinematicCharacters") && (Group is null || x.Group == Group) ).ToArray();
	}

	static PersonRole One( string id, string title, string[] files, bool armed = false, bool foe = false ) => new( id, title, files ) { Armed = armed, Foe = foe };
	static PersonRole One( string id, string title, bool armed = false, bool foe = false ) => One( id, title, new[] { id }, armed, foe );

	public static readonly PersonRole[] All =
	{
		One( "morgankarlmale", "Morgan Yu (Man)" ),
		One( "morgankarlfemale", "Morgan Yu (Woman)" ),
		One( "alexkarl", "Alex Yu" ),
		One( "mikhailailyushin", "Mikhaila Ilyushin" ),
		One( "dayoigwe", "Dr. Dayo Igwe" ),
		One( "sarahelazar", "Sarah Elazar", true ),
		One( "waltherdahl", "Walther Dahl", true, true ),
		One( "daniellesho", "Danielle Sho" ),
		One( "lukagolubkin", "Luka Golubkin" ),
		One( "aaroningram", "Aaron Ingram" ),
		One( "sylvianbellamy", "Dr. Sylvain Bellamy" ),
		One( "lorenzocalvino", "Dr. Lorenzo Calvino" ),
		One( "austincool", "Austin Cool", true ),
		One( "darcymaddox", "Darcy Maddox", true ),
		One( "kevinhague", "Kevin Hague", true ),
		One( "samhertz", "Sam Hertz", true ),
		One( "tamikohayashi", "Tamiko Hayashi", true ),
		One( "alfredrose", "Alfred Rose", true ),
		new( "guard", "Security Guard" ) { Group = "Security", Armed = true },
		new( "engineer", "Engineer" ) { Group = "Engineers" },
		new( "scientist", "Scientist" ) { Group = "Scientists" },
		new( "administrator", "Administrator" ) { Group = "Admin" },
		new( "volunteer", "Volunteer" ) { Group = "Volunteer" },
		new( "controlled", "Mind-Controlled Crew Member" ) { Controlled = true },
	};

	public static PersonRole Get( string id ) => All.FirstOrDefault( x => x.Id == id );
}
