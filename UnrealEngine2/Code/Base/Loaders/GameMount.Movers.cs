using Sandbox;
using System;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	sealed class MoverKeys( UnrealPackage package )
	{
		readonly Vector3[] positions = new Vector3[8];
		readonly Angles[] angles = new Angles[8];
		Vector3 origin;
		Angles rotation;
		int count = 2, bumpType, initialKey;
		float move = 1, stay = 4, delay;
		string state = "BumpOpenTimed";
		public string Tag { get; private set; } = "Mover";
		public bool OpensOnBump => state == "BumpOpenTimed";

		bool slave, glide = true, once;

		public bool CanOpen( bool linked ) => (OpensOnBump || (linked && state is ("TriggerOpenTimed" or "TriggerToggle" or "TriggerControl"))) && !slave && count is >= 2 and <= 8 &&
			(Array.Exists( positions, v => v != Vector3.Zero ) || Array.Exists( angles, a => a != Angles.Zero ));

		public void Read( ExportReader reader, PropertyTag tag )
		{
			switch ( tag.Name )
			{
				case "InitialState": state = package.Names[reader.ReadIndex()]; break;
				case "Tag": Tag = package.Names[reader.ReadIndex()]; break;
				case "BasePos": origin = reader.ReadVector(); break;
				case "BaseRot": rotation = reader.ReadRotator(); break;
				case "KeyPos" when (uint)tag.ArrayIndex < positions.Length: positions[tag.ArrayIndex] = reader.ReadVector(); break;
				case "KeyRot" when (uint)tag.ArrayIndex < angles.Length: angles[tag.ArrayIndex] = reader.ReadRotator(); break;
				case "KeyNum": initialKey = reader.ReadByte(); break;
				case "NumKeys": count = reader.ReadByte(); break;
				case "BumpType": bumpType = reader.ReadByte(); break;
				case "MoverGlideType": glide = reader.ReadByte() == 1; break;
				case "MoveTime": move = reader.ReadSingle(); break;
				case "StayOpenTime": stay = reader.ReadSingle(); break;
				case "DelayTime": delay = reader.ReadSingle(); break;
				case "bTriggerOnceOnly": once = tag.BoolValue; break;
				case "bSlave": slave = tag.BoolValue; break;
			}
		}

		public TimedMover Build( GameMount host, UnrealPlacedActor placed, string name, string owner )
		{
			var obj = new GameObject( true, name ) { NetworkMode = NetworkMode.Object };
			obj.LocalPosition = ToEngine( placed.Location ) * host.UnitsToInches;
			obj.LocalRotation = placed.Rotation;
			var mesh = new GameObject( obj, true, "Mesh" );
			mesh.LocalScale = placed.Scale;
			mesh.LocalPosition = -ToEngine( placed.PrePivot * placed.Scale ) * host.UnitsToInches;
			var model = host.AddPlacedMesh( mesh, package, owner, placed );
			if ( placed.Collides && placed.BlocksActors )
			{
				mesh.AddComponent<ModelCollider>().Model = model;
				var body = obj.AddComponent<Rigidbody>();
				body.MotionEnabled = false;
				body.CollisionEventsEnabled = OpensOnBump;
			}
			var mover = obj.AddComponent<TimedMover>();
			mover.OpensOnBump = OpensOnBump;
			mover.InitialKey = initialKey;
			mover.Mode = state switch
			{
				"TriggerControl" => TimedMover.TriggerMode.Control,
				"TriggerToggle" => TimedMover.TriggerMode.Toggle,
				_ => TimedMover.TriggerMode.Timed
			};
			mover.Positions = Array.ConvertAll( positions[..count], p => ToEngine( origin + p ) * host.UnitsToInches );
			mover.Rotations = Array.ConvertAll( angles[..count], a => rotation + a );
			mover.Bump = (TimedMover.BumpType)bumpType;
			mover.MoveTime = move;
			mover.StayOpenTime = stay;
			mover.Delay = delay;
			mover.Glide = glide;
			mover.Once = once;
			return mover;
		}
	}
}
