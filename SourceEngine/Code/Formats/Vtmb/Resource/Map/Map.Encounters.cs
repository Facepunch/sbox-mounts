using System;
using System.IO;

namespace Source1.Vtmb;

partial class MapLoader
{
	private void BuildEncounterTriggers( BspFile bsp, GameObject parent,
		List<(MapEntity Entity, int Model)> triggers, List<NpcSpawn> hiddenNpcs )
	{
		if ( hiddenNpcs.Count == 0 ) return;
		var targets = hiddenNpcs.ToLookup( spawn => spawn.GameObject.Name, StringComparer.OrdinalIgnoreCase );
		foreach ( var (entity, model) in triggers )
		{
			try
			{
				if ( (entity.Integer( "spawnflags" ) & 1) == 0 || entity.Integer( "StartDisabled" ) != 0
					|| entity.Integer( "StartHidden" ) != 0 || !string.IsNullOrWhiteSpace( entity.Get( "filtername" ) ) )
					continue;

				var actions = new List<Doo.Block>();
				foreach ( var (output, value) in entity.KeyValues )
				{
					if ( !output.Equals( "OnTrigger", StringComparison.OrdinalIgnoreCase )
						&& !output.Equals( "OnStartTouch", StringComparison.OrdinalIgnoreCase ) )
						continue;

					var separator = value.Contains( '\x1b' ) ? '\x1b' : ',';
					var fields = value.Split( separator, 3 );
					if ( fields.Length < 2 || !fields[1].Equals( "ScriptUnhide", StringComparison.OrdinalIgnoreCase ) )
						continue;
					// Bloodlines appends two empty fields to these connections.
					var connection = BspEntityConnection.Read( output, value.TrimEnd( separator ) );
					if ( connection.Parameter.Length != 0 ) continue;
					foreach ( var target in targets[connection.Target] )
						actions.Add( target.Call( nameof( NpcSpawn.Reveal ), new Doo.LiteralExpression { LiteralValue = connection.Delay } ) );
				}
				if ( actions.Count == 0 ) continue;

				var volume = new GameObject( parent, true, entity.Get( "targetname", "trigger_once" ) )
				{
					IsStatic = true,
					LocalPosition = entity.Vector( "origin" ),
					LocalRotation = Rotation.From( entity.Angles )
				};
				BuildWorldPhysics( bsp, volume, model );
				var colliders = volume.GetComponentsInChildren<PhysicsCollider>( true ).ToArray();
				if ( colliders.Length == 0 && !BuildEncounterBox( bsp, volume, model ) )
				{
					volume.Destroy();
					continue;
				}
				foreach ( var collider in colliders ) collider.IsTrigger = true;
				var trigger = volume.AddComponent<PlayerTrigger>();
				trigger.Wait = -1;
				trigger.Activate = new Doo { Body = actions };
			}
			catch ( Exception e ) when ( e is InvalidDataException or FileNotFoundException or NotSupportedException )
			{
				Warn( $"encounter trigger '{entity.Get( "targetname", $"*{model}" )}' was not imported: {e.Message}" );
			}
		}
	}

	private static bool BuildEncounterBox( BspFile bsp, GameObject volume, int model )
	{
		// Thin trigger brushes can lack a usable physics solid, as in the Ash sewer.
		var brushes = bsp.ModelBrushes( model );
		if ( brushes.Count != 1 || brushes[0].Length != 6 ) return false;
		var normals = brushes[0].Select( plane => plane.Normal ).ToHashSet();
		if ( !normals.SetEquals( [Vector3.Forward, Vector3.Backward, Vector3.Left, Vector3.Right, Vector3.Up, Vector3.Down] ) )
			return false;

		var bounds = bsp.Models[model];
		var box = volume.AddComponent<BoxCollider>();
		box.Center = (bounds.Mins + bounds.Maxs) * 0.5f;
		box.Scale = bounds.Maxs - bounds.Mins;
		box.IsTrigger = true;
		return true;
	}
}
