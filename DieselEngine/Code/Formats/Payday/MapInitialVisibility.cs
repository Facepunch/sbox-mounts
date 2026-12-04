namespace Diesel;

/// <summary>Initial placement visibility, without running heist events or future mission branches.</summary>
sealed class MapInitialVisibility
{
	readonly BundleDatabase database;
	readonly Dictionary<int, List<string>> sequences = [];
	readonly Dictionary<(string Unit, string States), bool> hidden = [];

	public MapInitialVisibility( BundleDatabase database, MissionData mission )
	{
		this.database = database;
		var active = mission.Scripts.Where( s => s.ActivateOnParsed ).Select( s => s.Name ).ToHashSet();
		var visited = new HashSet<int>();
		void Visit( MissionData.Element element )
		{
			if ( !element.Enabled || element.BaseDelay != 0 || !active.Contains( element.Script ) || !visited.Add( element.Id ) ) return;
			// Follow only unconditional links and immediate sequence calls.
			if ( element.Class is not ("MissionScriptElement" or "ElementUnitSequence") ) return;
			if ( element.Class == "ElementUnitSequence" )
				foreach ( var entry in element.Values.Table( "trigger_list" )?.Children ?? [] )
				{
					if ( entry.GetValueOrDefault( "time" ) is not (float and 0f)
						|| entry.GetValueOrDefault( "notify_unit_id" ) is not float id
						|| entry.Text( "notify_unit_sequence" ) is not { Length: > 0 } sequence ) continue;
					if ( !sequences.TryGetValue( (int)id, out var list ) ) sequences[(int)id] = list = [];
					list.Add( sequence );
				}
			foreach ( var link in element.OnExecuted )
				if ( link.Delay == 0 && mission.Elements.TryGetValue( link.Id, out var next ) ) Visit( next );
		}
		foreach ( var script in mission.Scripts.Where( s => s.ActivateOnParsed ) )
			foreach ( var element in script.Elements.Where( e => e.ExecuteOnStartup ) ) Visit( element );
	}

	public bool IsHidden( ScriptTable placement )
	{
		string unit = placement.Text( "name" );
		var states = new List<string> { placement.Text( "mesh_variation" ) is { Length: > 0 } variation ? variation : "default" };
		if ( sequences.TryGetValue( (int)placement.Number( "unit_id" ), out var initial ) ) states.AddRange( initial );
		var key = (unit, string.Join( "\n", states ));
		if ( hidden.TryGetValue( key, out bool cached ) ) return cached;
		return hidden[key] = ReadHidden();

		bool ReadHidden()
		{
			var units = database.Units;
			if ( units.Unit( unit ) is not { } definition || units.Object( units.ObjectPath( unit ) ) is not { } obj
				|| units.SequenceManager( obj ) is not { } manager ) return false;
			var visibility = new SequenceVisibility();
			var graphics = UnitGeometry.GraphicsObjects( obj ).Select( g => g.Attribute( "name" ) ).ToHashSet();
			var bodies = (obj.Element( "bodies" )?.Elements( "body" ) ?? []).Select( b => b.Attribute( "name" ) ).ToHashSet();
			foreach ( var state in states )
			{
				var change = SequenceVisibility.Read( manager, state, lenient: true, immediateOnly: true );
				if ( change is null ) continue;
				// Shared sequence files also name meshes belonging to other variants.
				foreach ( var (name, enabled) in change.Objects ) if ( graphics.Contains( name ) ) visibility.Objects[name] = enabled;
				foreach ( var (name, enabled) in change.Bodies ) if ( bodies.Contains( name ) ) visibility.Bodies[name] = enabled;
			}
			if ( visibility.Objects.Count + visibility.Bodies.Count == 0 ) return false;
			var geometry = UnitGeometry.Read( definition, obj, visibility );
			// Omit fully hidden units; validate partial states through the normal importer.
			return geometry.Graphics.Count == 0 && geometry.Collision.Count == 0;
		}
	}
}
