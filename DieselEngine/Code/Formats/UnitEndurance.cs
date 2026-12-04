namespace Diesel;

/// <summary>
/// Per-body endurance stages from the sequence manager, in source damage units.
/// Stages run once, in order, when accumulated damage of any type reaches its threshold.
/// </summary>
sealed class UnitEndurance
{
	public sealed record Stage( Dictionary<string, float> Thresholds, string[] Sequences );

	/// <summary>Endurance stages per body name.</summary>
	public Dictionary<string, List<Stage>> Bodies { get; } = new( StringComparer.Ordinal );
	/// <summary>Bodies enabled in the unit's default state (object XML <c>enabled</c> attribute).</summary>
	public HashSet<string> DefaultEnabledBodies { get; } = new( StringComparer.Ordinal );
	/// <summary>The sequence manager script, for evaluating sequences' body toggles.</summary>
	public ScriptTable Manager { get; init; }

	public static UnitEndurance Read( ScriptTable manager, XmlNode obj )
	{
		var unit = manager?.Table( "unit" );
		if ( unit is null ) return null;
		var result = new UnitEndurance { Manager = manager };
		foreach ( var body in obj?.Element( "bodies" )?.Elements( "body" ) ?? [] )
			if ( body.Attribute( "name" ) is { } name && body.Attribute( "enabled" )?.Trim() != "false" ) result.DefaultEnabledBodies.Add( name );
		foreach ( var body in SequenceVisibility.Ordered( unit ).Where( t => t.Meta == "body" ) )
		{
			if ( SequenceVisibility.Literal( body.Text( "name" ) ) is not { } name ) continue;
			var stages = new List<Stage>();
			foreach ( var endurance in SequenceVisibility.Ordered( body ).Where( t => t.Meta == "endurance" ) )
			{
				var thresholds = endurance.Where( p => p.Value is float f && float.IsFinite( f ) && f >= 0 )
					.ToDictionary( p => p.Key, p => (float)p.Value, StringComparer.Ordinal );
				var sequences = SequenceVisibility.Ordered( endurance ).Where( a => a.Meta == "run_sequence" )
					.Select( a => SequenceVisibility.Literal( a.Text( "name" ) ) ).Where( n => n is not null ).ToArray();
				if ( thresholds.Count > 0 && sequences.Length > 0 ) stages.Add( new( thresholds, sequences ) );
			}
			if ( stages.Count > 0 ) result.Bodies[name] = stages;
		}
		return result.Bodies.Count > 0 ? result : null;
	}

	/// <summary>Body enable/disable toggles a sequence applies (lenient: literal actions only, following run_sequence).</summary>
	public IReadOnlyDictionary<string, bool> BodyToggles( string sequence ) =>
		SequenceVisibility.Read( Manager, sequence, lenient: true )?.Bodies ?? new Dictionary<string, bool>();
}
