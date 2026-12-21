using System;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Postal2;

public sealed partial class GameMount
{
	string dayBlockerMesh;

	private protected override UnrealPlacedActor ReadLevelScenery( Stream stream, UnrealPackage package, UnrealPackage.Export actor, string type, out string defaultMesh )
	{
		defaultMesh = dayBlockerMesh;
		if ( type != "DayBlocker" ) return null;

		string group = "";
		bool destroyWhenNeeded = false;
		var placed = new UnrealPlacedActor( stream, package, actor, readExtra: (reader, tag) =>
		{
			if ( tag.Name == "Group" ) group = package.Names[reader.ReadIndex()];
			if ( tag.Name == "bDestroyOnDayNeeded" ) destroyWhenNeeded = tag.BoolValue;
		} );

		return OpeningDayGroup( group ) != destroyWhenNeeded ? placed : null;
	}

	// Standalone scenes use the ordinary opening-day layout.
	static bool OpeningDayGroup( string group ) => !group.Contains( "Seasonal", StringComparison.OrdinalIgnoreCase )
		&& (group.Contains( "DAY_A", StringComparison.OrdinalIgnoreCase )
			|| (!group.Contains( "DAY_", StringComparison.OrdinalIgnoreCase ) && !group.Contains( "DEMO", StringComparison.OrdinalIgnoreCase )));
}
