using Sandbox;
using Sandbox.Mounting;
using System.Linq;
using UnrealEngine2.Formats;
using UnrealEngine2.Postal2.Npcs;

namespace UnrealEngine2.Postal2;

public sealed partial class GameMount
{
	sealed class ProtestPrefab : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			const string map = "rwsblock";
			using var stream = Host.GameFiles.OpenRead( $"Maps/{map}.fuk" );
			var package = new UnrealPackage( stream );
			var world = package.Exports.First( e => package.ClassName( e ) == "Level" && e.Object.Outer == 0 );
			var level = UnrealLevel.Read( stream, package, world );
			var layout = new ProtestLayout();
			foreach ( var id in level.Actors )
			{
				if ( id == 0 ) continue;
				var actor = package.Exports[id - 1];
				switch ( package.ClassName( actor ) )
				{
					case "ProtestorInfo": layout.ReadGroup( Host, stream, package, actor, map ); break;
					case "LoopPoint": layout.ReadPoint( stream, package, actor ); break;
				}
			}
			var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", "RWS protest crowd" ).WithMetadata( "Group", Host.Title );
			using ( builder.Scope() )
			{
				Game.ActiveScene.Enabled = false;
				var root = new GameObject( true, "RWS protest crowd" ) { NetworkMode = NetworkMode.Object };
				var population = new MapPopulation( Host.ReadBalance( stream, package, level ) );
				foreach ( var id in level.Actors )
				{
					if ( id == 0 ) continue;
					var actor = package.Exports[id - 1];
					if ( !Host.mapPawns.TryGetValue( package.ObjectPath( actor.Class, map ), out var pawn ) ) continue;
					using var reader = new ExportReader( stream, package, actor );
					reader.ReadActorHeader( actor );
					while ( reader.ReadTag( out var tag ) )
					{
						if ( tag.Name == "Tag" )
						{
							if ( layout.Includes( reader.ReadObjectName() ) ) Host.AddPawn( stream, package, actor, map, pawn, population, layout );
							break;
						}
						stream.Position = tag.End;
					}
				}
				layout.Connect( root );
				var members = root.GetComponentsInChildren<MountedPawn>( true ).ToArray();
				if ( members.Length == 0 ) return null;
				var center = Vector3.Zero;
				foreach ( var member in members ) center += member.WorldPosition;
				center = (center / members.Length).WithZ( members.Min( p => p.WorldPosition.z ) );
				foreach ( var child in root.Children ) child.LocalPosition -= center;
			}
			return builder.Create();
		}
	}
}
