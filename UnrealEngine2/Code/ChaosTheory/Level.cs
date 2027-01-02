using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnrealEngine2.Formats;

namespace UnrealEngine2.ChaosTheory;

// Retail .scl maps contain a BSP world plus instances of meshes from the UMD.
// Keep coordinates in Unreal space until the scene is built.
internal sealed class Level
{
	internal readonly record struct Pose( Vector3 Position, Rotation Rotation );
	internal readonly record struct DoorMotion( Vector3 Slide, float FrontYaw = 0, float BackYaw = 0, bool Hatch = false );
	internal sealed record Placement( string Model, Pose Pose, Vector3 Scale, Vector3 Pivot, bool Visible, bool Solid, DoorMotion? Door = null );
	internal sealed record Light( Pose Pose, float Radius, byte Hue, byte Saturation, byte Brightness, float Cone );

	internal List<Pose> Starts { get; } = new();
	internal List<Placement> Placements { get; } = new();
	internal List<Light> Lights { get; } = new();
	internal Vector3? SkyOrigin { get; private set; }
	internal BspWorld World { get; }

	internal Level( BspWorld world ) => World = world;

	internal Level( Stream stream, string name, bool editor = false )
	{
		var package = new UnrealPackage( stream, PackageFormat.ChaosTheory );
		var world = package.Exports.Where( e => package.ClassName( e ) == "Model" ).MaxBy( e => e.Size );
		using ( var reader = new ExportReader( stream, package, world ) )
		{
			while ( reader.ReadTag( out var tag ) ) stream.Position = tag.End;
			World = new BspWorld( reader, reader.End, id => ResourceCatalog.MaterialKey( package, id, name ), editor );
		}

		foreach ( var export in package.Exports )
		{
			if ( (export.Flags & 0x02000000) == 0 ) continue;
			var kind = package.ClassName( export );
			if ( kind is "E3DMapSystem" or "NavMeshActor" or "EAIZone" ) continue;
			ReadActor( stream, package, name, export, kind );
		}
		if ( Starts.Count == 0 ) throw new InvalidDataException( "No player start in level." );
	}

	void ReadActor( Stream stream, UnrealPackage package, string name, UnrealPackage.Export export, string kind )
	{
		using var reader = new ExportReader( stream, package, export );
		reader.ReadActorHeader( export );
		var position = Vector3.Zero;
		var rotation = Rotation.Identity;
		var pivot = Vector3.Zero;
		// Class defaults when the level doesn't override the door travel.
		var slide = new Vector3( -128, 0, 0 );
		var hatch = new Vector3( -101, 0, 0 );
		float front = 90, back = -90;
		var scale = Vector3.One;
		float uniform = 1;
		int mesh = 0;
		bool hidden = false, collision = true;
		byte brightness = 128, hue = 0, saturation = 255, effect = 0, lightType = 1;
		float radius = 1000, width = 100, height = 100, distance = 100;

		while ( reader.ReadTag( out var tag ) )
		{
			// Nested arrays can occupy a few bytes more than their size tag
			// when the last object reference needs a longer compact index.
			if ( tag.Type == 9 && ((kind == "EElevatorPanel" && tag.Name == "Floors") ||
				(kind == "EElectroChromaticTrigger" && tag.Name == "GlassSet")) )
			{
				int count = reader.ReadIndex();
				if ( count is < 0 or > 8192 ) throw new InvalidDataException( "Invalid actor array." );
				for ( int i = 0; i < count; i++ )
					while ( reader.ReadTag( out var child ) ) stream.Position = child.End;
				if ( stream.Position < tag.End || stream.Position > tag.End + count )
					throw new InvalidDataException( "Invalid actor array size." );
				continue;
			}

			switch ( (tag.Name, tag.Type) )
			{
				case ("Location", 10 ): position = ReadVector( reader ); break;
				case ("SlideOffset", 10 ): slide = ReadVector( reader ); break;
				case ("OpenOffset", 10 ) when kind == "ETrapMover": hatch = ReadVector( reader ); break;
				case ("FrontRotation", 10 ): front = ReadRotation( reader ).Angles().yaw; break;
				case ("BackRotation", 10 ): back = ReadRotation( reader ).Angles().yaw; break;
				case ("PrePivot", 10 ): pivot = ReadVector( reader ); break;
				case ("Rotation", 10 ): rotation = ReadRotation( reader ); break;
				case ("DrawScale3D", 10 ): scale = ReadVector( reader ); break;
				case ("DrawScale", 4 ): uniform = reader.ReadSingle(); break;
				case ("StaticMesh", 5 ): mesh = reader.ReadIndex(); break;
				case ("bHidden", 3 ): hidden = tag.BoolValue; break;
				case ("bUseCollision", 3 ): collision = tag.BoolValue; break;
				case ("LightType", 1 ): lightType = reader.ReadByte(); break;
				case ("LightEffect", 1 ): effect = reader.ReadByte(); break;
				case ("LightHue", 1 ): hue = reader.ReadByte(); break;
				case ("LightSaturation", 1 ): saturation = reader.ReadByte(); break;
				case ("LightBrightness", 1 ): brightness = reader.ReadByte(); break;
				case ("DiffuseRadius", 4 ): radius = reader.ReadSingle(); break;
				case ("SpotNearWidth", 4 ): width = reader.ReadSingle(); break;
				case ("SpotNearHeight", 4 ): height = reader.ReadSingle(); break;
				case ("SpotCenterZ", 4 ): distance = reader.ReadSingle(); break;
			}
			if ( stream.Position > tag.End ) throw new InvalidDataException( "Short actor property." );
			stream.Position = tag.End;
		}

		var pose = new Pose( position, rotation );
		if ( kind == "EchelonPlayerStart" ) Starts.Add( pose );
		if ( kind.Contains( "SkyZone" ) ) SkyOrigin = position;
		if ( kind is "ELight" or "Light" && brightness > 0 && lightType != 0 && radius > 0 )
		{
			float cone = 0;
			if ( effect is 1 or 3 or 4 && width > 0 && height > 0 )
			{
				float angle = MathF.Atan2( MathF.Sqrt( width * height ) * 0.5f, MathF.Max( 1, distance ) );
				cone = Math.Clamp( angle * 180 / MathF.PI, 5, 78 );
			}
			Lights.Add( new( pose, radius, hue, saturation, brightness, cone ) );
		}

		if ( mesh == 0 || (hidden && kind != "CollisionMeshActor") ) return;
		var path = ResourceCatalog.Normalize( package.ObjectPath( mesh, name ) );
		if ( path.StartsWith( "opsatmap_obj/" ) ) return;
		bool visible = kind != "CollisionMeshActor" && !path.EndsWith( "_col" );
		bool solid = kind switch
		{
			"StaticMeshActor" or "CollisionMeshActor" => collision,
			"EPuddle" or "EWaterPlane" => false,
			_ => true
		};

		scale *= uniform;
		if ( !float.IsFinite( scale.LengthSquared ) ) throw new InvalidDataException( "Invalid actor scale." );
		DoorMotion? door = kind switch
		{
			"ESwingingDoor" or "EFireDoor" => new DoorMotion( Vector3.Zero, front, back ),
			"ESlidingDoor" => new DoorMotion( slide ),
			"ETrapMover" => new DoorMotion( hatch, Hatch: true ),
			_ => null
		};
		Placements.Add( new( path, pose, scale, pivot, visible, solid, door ) );
	}

	internal static Rotation ReadRotation( BinaryReader reader )
	{
		const float turn = 360f / 65536;
		return Rotation.From( -turn * reader.ReadInt32(), -turn * reader.ReadInt32(), turn * reader.ReadInt32() );
	}

	internal static Vector3 ReadVector( BinaryReader reader )
	{
		var v = new Vector3( reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() );
		return float.IsFinite( v.LengthSquared ) ? v : throw new InvalidDataException( "Invalid level vector." );
	}
}
