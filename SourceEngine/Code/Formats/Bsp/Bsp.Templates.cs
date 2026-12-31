using System;

namespace Source1;

internal partial class BspFile
{
	// Runtime instances must measure local offsets in the frame where the
	// template members were actually built, including this startup placement.
	internal readonly Dictionary<MapEntity, Transform> PlacedTemplateOrigins = [];

	// A single unconditional spawn can be placed before creating models, physics and I/O.
	// Keep the original names so connections between the template members still resolve.
	private void PlaceStartupTemplates()
	{
		if ( !Entities.Any( e => e.Get( "classname" ) == "env_entity_maker" ) ) return;
		var makers = StartupMakers().Distinct().ToLookup( e => e.Get( "EntityTemplate" ), StringComparer.OrdinalIgnoreCase );
		if ( makers.Count == 0 ) return;

		var placements = new Dictionary<MapEntity, Transform>();
		foreach ( var template in Entities )
		{
			if ( template.Get( "classname" ) != "point_template" || (template.Integer( "spawnflags" ) & 1) != 0 ) continue;
			var instances = makers[template.Get( "targetname" )];
			if ( instances.Count() != 1 ) continue;
			var anchor = template.Transform;
			var spawn = instances.First().Transform;
			if ( anchor == spawn ) continue;
			PlacedTemplateOrigins[template] = spawn;

			foreach ( var (key, name) in template.KeyValues )
			{
				if ( !key.StartsWith( "Template", StringComparison.OrdinalIgnoreCase ) || string.IsNullOrEmpty( name ) ) continue;
				foreach ( var member in BspEntityConnection.ResolveTargets( template, name, Entities ) )
					placements[member] = spawn.ToWorld( anchor.ToLocal( member.Transform ) );
			}
		}

		for ( var i = 0; i < Entities.Count; i++ )
			if ( placements.TryGetValue( Entities[i], out var transform ) )
				Entities[i] = Entities[i].At( transform );
	}

	private IEnumerable<MapEntity> StartupMakers()
	{
		foreach ( var auto in Entities )
		{
			if ( auto.Get( "classname" ) != "logic_auto" || !string.IsNullOrEmpty( auto.Get( "globalstate" ) ) ) continue;
			foreach ( var (key, value) in auto.KeyValues )
			{
				if ( !key.Equals( "OnMapSpawn", StringComparison.OrdinalIgnoreCase ) ) continue;
				var output = BspEntityConnection.Read( key, value );
				if ( !output.Input.Equals( "ForceSpawn", StringComparison.OrdinalIgnoreCase ) || output.Delay > 0 ) continue;
				foreach ( var target in BspEntityConnection.ResolveTargets( auto, output.Target, Entities ) )
					if ( target.Get( "classname" ) == "env_entity_maker" ) yield return target;
			}
		}
	}
}
