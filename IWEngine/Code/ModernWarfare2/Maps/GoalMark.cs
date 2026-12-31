namespace IWEngine.ModernWarfare2;

/// <summary>Where a map has something to fight for in one of the ways to play.</summary>
/// <param name="Name">The game's name for such a place.</param>
/// <param name="Label">Which one of several, as in "a", or nothing.</param>
/// <param name="Model">What stands there.</param>
sealed record GoalMark( string Name, string Label, Transform At, string Model )
{
	static string[] Names => ["flag_primary", "bombzone", "sd_bomb", "sab_bomb", "sab_bomb_allies", "sab_bomb_axis", "ctf_flag_allies", "ctf_flag_axis", "hq_hardpoint"];

	public static GoalMark[] Read( Dictionary<string, string>[] things, Func<Dictionary<string, string>, Transform> placeOf )
	{
		var found = new List<GoalMark>();
		foreach ( var thing in things )
		{
			if ( thing.GetValueOrDefault( "targetname" ) is not { } name || !Names.Contains( name ) ) continue;
			var model = thing.GetValueOrDefault( "model" );
			var at = placeOf( thing );
			// Bombs go onto a crate or something like that, which the place itself only points at
			if ( model is null or ['*' or '?', ..] )
			{
				model = null;
				if ( thing.GetValueOrDefault( "target" ) is { } target && things.FirstOrDefault( x => x.GetValueOrDefault( "targetname" ) == target && x.GetValueOrDefault( "model" ) is { } its && its[0] is not ('*' or '?') ) is { } stands ) (model, at) = (stands["model"], placeOf( stands ));
			}
			found.Add( new( name, thing.GetValueOrDefault( "script_label" )?.Trim( '_' ) ?? "", at, model ) );
		}
		return found.ToArray();
	}
}
