using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnrealEngine2.Formats;

namespace UnrealEngine2.ChaosTheory;

internal static class VersusLevel
{
	internal static Level Read( VersusPackage package, byte[] bytes, VersusAssets assets, bool editor )
	{
		var counts = new Dictionary<int, int>();
		var starts = new List<Level.Pose>();
		var teamStarts = new List<Level.Pose>();
		var lights = new List<Level.Light>();
		var actors = new List<(int Mesh, Level.Pose Pose, Vector3 Scale, Level.DoorMotion? Door)>();
		foreach ( int id in package.Exports )
		{
			if ( !package[id].Actor ) continue;
			using var reader = package.Open( bytes, id );
			Vector3? location = null, scale = null;
			var rotation = Rotation.Identity;
			float uniform = 1, brightness = 64, radius = 64;
			int mesh = 0, instance = 0;
			Vector3 travel = Vector3.Zero;
			bool complex = false;
			byte hue = 0, saturation = 255, type = 1, effect = 0, cone = 96;
			foreach ( var property in package.Properties( reader ) )
			{
				switch ( (property.Key, property.Type) )
				{
					case (1285670 or 1285690, 10 ) when property.Slot > 0: // KeyPos
						var offset = Level.ReadVector( reader );
						if ( travel.LengthSquared > 0 && (offset - travel).Length > 1 ) complex = true;
						else travel = offset;
						break;
					case (1285666 or 1285686, 10 ) when property.Slot > 0: // KeyRot
						complex = true;
						break;
					case (211, 10 ): location = Level.ReadVector( reader ); break;
					case (1418, 10 ): rotation = Level.ReadRotation( reader ); break;
					case (2226, 4 ): uniform = reader.ReadSingle(); break;
					case (1283677, 10 ): scale = Level.ReadVector( reader ); break;
					case (1283691, 10 ): scale ??= Level.ReadVector( reader ); break;
					case (146, 5 ): mesh = reader.ReadIndex(); break;
					case (157819, 5 ): instance = reader.ReadIndex(); break;
					case (2007, 4 ): brightness = reader.ReadSingle(); break;
					case (2008, 4 ): radius = reader.ReadSingle(); break;
					case (1915, 1 ): type = reader.ReadByte(); break;
					case (1940, 1 ): effect = reader.ReadByte(); break;
					case (1942, 1 ): hue = reader.ReadByte(); break;
					case (1943, 1 ): saturation = reader.ReadByte(); break;
					case (1284377, 1 ): cone = reader.ReadByte(); break;
				}
			}

			int kind = package.Kind( id );
			var pose = new Level.Pose( location ?? Vector3.Zero, rotation );
			if ( location.HasValue && kind == 1159 ) starts.Add( pose );
			if ( location.HasValue && kind is 1289631 or 1289862 ) teamStarts.Add( pose );
			if ( kind is 1167 or 40146 && type != 0 && brightness > 0 && radius > 0 )
			{
				float angle = effect is 8 or 12 ? Math.Clamp( 8 + cone * 0.35f, 10, 76 ) : 0;
				lights.Add( new( pose, radius * 25, hue, saturation, (byte)Math.Clamp( brightness, 1, 255 ), angle ) );
			}

			if ( mesh == 0 ) continue;
			var size = (scale ?? Vector3.One) * uniform;
			if ( !float.IsFinite( size.LengthSquared ) ) throw new InvalidDataException( "Invalid Versus mesh scale." );
			// Key positions are world offsets. A panel can have the same
			// offset at several keys. Exclude paths with multiple destinations
			// and rotation. Check the mesh dimensions before attaching a door.
			Level.DoorMotion? door = !complex && kind is 1094 or 751943 or 751944 &&
				travel.Length is > 40 and < 640
				? new Level.DoorMotion( travel ) : null;
			actors.Add( (mesh, pose, size, door) );
			if ( package.Name == "clu04" && instance > 0 )
			{
				using var data = package.Open( bytes, instance );
				foreach ( var _ in package.Properties( data ) ) { }
				counts[mesh] = data.ReadIndex();
			}
		}

		if ( package.Name == "clu04" ) assets.MatchClub( counts );
		var world = package.Exports.Where( i => package.Kind( i ) == 157845 ).MaxBy( i => package[i].Size );
		using var bsp = package.Open( bytes, world );
		foreach ( var _ in package.Properties( bsp ) ) { }
		var level = new Level( new BspWorld( bsp, bsp.BaseStream.Length, id => assets.Material( package, id ), editor, true ) );
		level.Starts.AddRange( starts );
		level.Starts.AddRange( teamStarts );
		if ( level.Starts.Count == 0 ) throw new InvalidDataException( "No Versus player starts." );
		level.Lights.AddRange( lights );
		foreach ( var actor in actors )
			level.Placements.Add( new( assets.Model( actor.Mesh ), actor.Pose, actor.Scale, Vector3.Zero, true, true, actor.Door ) );
		return level;
	}
}
