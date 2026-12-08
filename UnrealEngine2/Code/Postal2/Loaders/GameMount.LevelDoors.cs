using Sandbox;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Postal2;

public sealed partial class GameMount
{
	void AddDoor( Stream stream, UnrealPackage package, UnrealPackage.Export export, string owner )
	{
		Vector3 front = default, back = default;
		Angles frontAngles = default, backAngles = default;
		bool lockFront = false, lockBack = false, staysLocked = false;
		float seconds = 1;
		bool glide = true;
		var placed = new UnrealPlacedActor( stream, package, export, readExtra: (reader, tag) =>
		{
			switch ( tag.Name )
			{
				case "KeyPos" when tag.ArrayIndex == 1: back = reader.ReadVector(); break;
				case "KeyPos" when tag.ArrayIndex == 3: front = reader.ReadVector(); break;
				case "KeyRot" when tag.ArrayIndex == 1: backAngles = reader.ReadRotator(); break;
				case "KeyRot" when tag.ArrayIndex == 3: frontAngles = reader.ReadRotator(); break;
				case "MoveTime": seconds = reader.ReadSingle(); break;
				case "MoverGlideType": glide = reader.ReadByte() == 1; break;
				case "LockedFront": lockFront = tag.BoolValue; break;
				case "LockedBack": lockBack = tag.BoolValue; break;
				case "StaysLocked": staysLocked = tag.BoolValue; break;
			}
		} );
		if ( placed.Hidden || placed.StaticMesh == 0 ) return;
		var obj = new GameObject( true, package.Names[export.Object.Name] ) { NetworkMode = NetworkMode.Object };
		obj.LocalPosition = ConvertPosition( placed.Location );
		obj.LocalRotation = placed.Rotation;
		var mesh = new GameObject( obj, true, "Mesh" );
		mesh.LocalPosition = -ConvertPosition( placed.PrePivot * placed.Scale );
		mesh.LocalScale = placed.Scale;
		var model = AddPlacedMesh( mesh, package, owner, placed );
		if ( placed.Collides )
		{
			var body = obj.AddComponent<Rigidbody>();
			body.MotionEnabled = false;
			body.CollisionEventsEnabled = true;
			mesh.AddComponent<ModelCollider>().Model = model;
		}
		var door = obj.AddComponent<MapDoor>();
		door.FrontOffset = ConvertPosition( front );
		door.BackOffset = ConvertPosition( back );
		door.FrontAngles = frontAngles;
		door.BackAngles = backAngles;
		door.MoveTime = seconds;
		door.Glide = glide;
		door.FrontLocked = lockFront;
		door.BackLocked = lockBack;
		door.StaysLocked = staysLocked;

		Vector3 ConvertPosition( Vector3 v ) => v.WithY( -v.y ) * UnitsToInches;
	}
}
