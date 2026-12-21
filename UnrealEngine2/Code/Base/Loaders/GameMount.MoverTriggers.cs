using Sandbox;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	sealed class MoverTrigger( string name )
	{
		public string Event;
		public Vector3 Location;
		public float Radius = 40, HalfHeight = 40, ReTriggerDelay;
		public bool Active = true, Once;
		public int Type;
		public List<TimedMover> Targets = [];

		public void Build( GameObject world, float scale )
		{
			if ( Targets.Count == 0 ) return;
			var obj = new GameObject( world, false, name );
			obj.LocalPosition = ToEngine( Location ) * scale;
			var shape = obj.AddComponent<HullCollider>();
			shape.Type = HullCollider.PrimitiveType.Cylinder;
			shape.Height = 2 * HalfHeight * scale;
			shape.Radius = Radius * scale;
			shape.IsTrigger = true;
			var trigger = obj.AddComponent<MoverProximityTrigger>();
			trigger.Targets = Targets.ToArray();
			trigger.Type = (MoverProximityTrigger.Proximity)Type;
			trigger.Once = Once;
			trigger.Delay = ReTriggerDelay;
			obj.Enabled = true;
		}
	}

	sealed partial class LevelScene
	{
		ILookup<string, MoverTrigger> ReadMoverTriggers( Stream stream, UnrealLevel level )
		{
			var triggers = new List<MoverTrigger>();
			foreach ( int id in level.Actors )
			{
				if ( id <= 0 ) continue;
				var actor = package.Exports[id - 1];
				if ( package.ClassName( actor ) != "Trigger" ) continue;
				var trigger = new MoverTrigger( package.Names[actor.Object.Name] );
				var placed = new UnrealPlacedActor( stream, package, actor, readExtra: (r, tag) =>
				{
					switch ( tag.Name )
					{
						case "Event": trigger.Event = package.Names[r.ReadIndex()]; break;
						case "TriggerType": trigger.Type = r.ReadByte(); break;
						case "CollisionRadius": trigger.Radius = r.ReadSingle(); break;
						case "CollisionHeight": trigger.HalfHeight = r.ReadSingle(); break;
						case "bInitiallyActive": trigger.Active = tag.BoolValue; break;
						case "bTriggerOnceOnly": trigger.Once = tag.BoolValue; break;
						case "ReTriggerDelay": trigger.ReTriggerDelay = r.ReadSingle(); break;
					}
				} );
				trigger.Location = placed.Location;
				if ( placed.Collides && trigger.Active && trigger.Type is 0 or 1 or 3 or 5 && trigger.Event is not (null or "None") )
					triggers.Add( trigger );
			}
			return triggers.ToLookup( t => t.Event, StringComparer.OrdinalIgnoreCase );
		}
	}
}
