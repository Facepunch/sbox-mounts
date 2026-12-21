using Sandbox;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnrealEngine2.Formats;
using UnrealEngine2.Postal2.Npcs;

namespace UnrealEngine2.Postal2;

public sealed partial class GameMount
{
	sealed class ProtestLayout
	{
		readonly Dictionary<string, (Vector3 Position, float Speed, string Next)> points = new( StringComparer.OrdinalIgnoreCase );
		readonly List<(string Tag, MountedPawn Pawn)> pawns = [];
		sealed class Group
		{
			public string Name, Tag, First;
			public string[] Tags = [];
			public MountedPawn.VoiceLine[] Chants = [];
			public int Loops = 8;
			public bool Shuffle = true;
			public float Speed = 1;
			public AmbientSettings Audio;
		}

		readonly List<Group> groups = [];

		public void AddPawn( string tag, MountedPawn pawn )
		{
			if ( tag is not null && pawn.IsValid() ) pawns.Add( (tag, pawn) );
		}

		public void ReadPoint( Stream stream, UnrealPackage package, UnrealPackage.Export actor )
		{
			string name = null, next = null;
			float speed = 1;
			var placed = new UnrealPlacedActor( stream, package, actor, 1, (r, t) =>
			{
				if ( t.Name == "Tag" ) name = r.ReadObjectName();
				if ( t.Name == "NextPointTag" ) next = r.ReadObjectName();
				if ( t.Name == "WalkToReductionPct" ) speed = r.ReadSingle();
			} );
			if ( name is not null ) points.TryAdd( name, (placed.Location.WithY( -placed.Location.y ) * Units.InchesPerUnit, speed, next) );
		}

		public void ReadGroup( GameMount mount, Stream stream, UnrealPackage package, UnrealPackage.Export actor, string owner )
		{
			var group = new Group { Name = package.Names[actor.Object.Name], Audio = mount.ActorSoundDefaults };
			bool active = true;
			_ = new UnrealPlacedActor( stream, package, actor, 1, (r, t) =>
			{
				switch ( t.Name )
				{
					case "Group": active = OpeningDayGroup( r.ReadObjectName() ); break;
					case "Tag": group.Tag = r.ReadObjectName(); break;
					case "FirstLoopPointTag": group.First = r.ReadObjectName(); break;
					case "PawnTagList": group.Tags = r.ReadArray( t, r.ReadObjectName ); break;
					case "TimesToLoopEachSong": group.Loops = r.ReadInt32(); break;
					case "MoveReductionPct": group.Speed = r.ReadSingle(); break;
					case "bRandomizeSongOrder": group.Shuffle = t.BoolValue; break;
					case "Songs":
						group.Chants = r.ReadArray( t, () =>
						{
							string path = null;
							while ( r.ReadTag( t, out var field ) )
							{
								if ( field.Name == "ThisSong" )
								{
									int id = r.ReadIndex();
									if ( id != 0 ) path = mount.AssetUri( package, "sounds", package.ObjectPath( id, owner ), "vsnd" );
								}
								stream.Position = field.End;
							}
							return path is null ? default : new MountedPawn.VoiceLine( path, mount.ReadSoundDuration( path ) );
						} );
						break;
					default: group.Audio.Read( r, t ); break;
				}
			} );
			if ( active && group.First is not null ) groups.Add( group );
		}

		public bool Includes( string tag ) => groups.Any( g => g.Tags.Contains( tag, StringComparer.OrdinalIgnoreCase ) );

		public void Connect( GameObject parent = null )
		{
			var rows = new List<(string Tag, ProtestCrowd Crowd)>();
			foreach ( var group in groups )
			{
				var members = pawns.Where( p => group.Tags.Contains( p.Tag, StringComparer.OrdinalIgnoreCase ) ).Select( p => p.Pawn ).ToArray();
				if ( members.Length == 0 ) continue;
				var route = new List<ProtestCrowd.Waypoint>();
				var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
				var name = group.First;
				while ( name is not null && visited.Add( name ) && points.TryGetValue( name, out var point ) )
				{
					route.Add( new( point.Position, point.Speed * group.Speed ) );
					name = point.Next;
				}
				if ( route.Count == 0 ) continue;
				var obj = new GameObject( false, group.Name ) { NetworkMode = NetworkMode.Object };
				if ( parent.IsValid() )
				{
					obj.Parent = parent;
					foreach ( var member in members ) member.GameObject.SetParent( parent, true );
				}
				var crowd = obj.AddComponent<ProtestCrowd>();
				crowd.Route = route.ToArray();
				crowd.Members = members;
				crowd.Chants = group.Chants.Where( c => c.Duration > 0 ).ToArray();
				crowd.Repetitions = group.Loops;
				crowd.Shuffle = group.Shuffle;
				crowd.Distance = group.Audio.Radius * AmbientMaxRadius * Units.InchesPerUnit;
				crowd.Volume = group.Audio.Volume / 255f;
				crowd.Pitch = group.Audio.Pitch / 64f;
				foreach ( var member in members ) member.Protest = crowd;
				obj.Enabled = true;
				rows.Add( (group.Tag ?? "ProtestorInfo", crowd) );
			}
			foreach ( var linked in rows.GroupBy( row => row.Tag, StringComparer.OrdinalIgnoreCase ) )
			{
				if ( linked.Count() < 2 ) continue;
				var crowds = linked.Select( row => row.Crowd ).ToArray();
				foreach ( var row in crowds ) row.LinkedRows = crowds;
			}
		}
	}
}
