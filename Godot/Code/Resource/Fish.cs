using System;
using CrueltySquad.Godot;

namespace CrueltySquad;

public sealed partial class CrueltySquadMount
{
	const string FishFolder = "Imported_Mesh/Fish/";
	const string VertexColorShader = "shaders/crueltysquad/csq_vertexcolor.shader";

	readonly List<string> _fishModels = [];

	/// <summary>The kinds of fish in the game (Fish_Mesh.tscn's children), as model paths in the mount.</summary>
	public IReadOnlyList<string> FishModels => _fishModels;

	void RegisterFish( MountContext context )
	{
		_fishModels.Clear();
		foreach ( var entry in Pack.Entries.Where( e => e.Path.StartsWith( FishFolder, StringComparison.OrdinalIgnoreCase ) && e.Path.EndsWith( ".glb.import", StringComparison.OrdinalIgnoreCase ) ) )
		{
			var scene = entry.Path[..^".import".Length];
			// One has a vertex layout that isn't read, the other no colours.
			if ( scene.EndsWith( "/ballsfish.glb", StringComparison.OrdinalIgnoreCase ) || scene.EndsWith( "/skeleton.glb", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var path = $"fish/{System.IO.Path.GetFileNameWithoutExtension( scene ).ToLowerInvariant()}.vmdl";
			context.Add( ResourceType.Model, path, new FishModelLoader( scene ) { Flags = ResourceFlags.DeveloperOnly } );
			_fishModels.Add( path );
		}
	}

	Material _fishMaterial;

	internal Material FishMaterial => _fishMaterial ??= Material.Create( "crueltysquad/fish", VertexColorShader );

	/// <summary>A fish: its meshes, coloured by their vertices. Null for one that has no colours.</summary>
	internal Model BuildFish( string scene, string name )
	{
		var builder = Model.Builder.WithName( name );
		var any = false;
		foreach ( var part in PropAssembler.Assemble( GodotFiles, scene ).Parts )
		{
			if ( part.Colors is not { } colors || part.Normals is not { } normals || part.Indices.Length < 3 )
				continue;

			var vertices = new List<LightmapVertex>( part.Positions.Length );
			for ( var i = 0; i < part.Positions.Length; i++ )
				vertices.Add( new LightmapVertex
				{
					Position = PropModels.ToSbox( part.Positions[i] ),
					Normal = PropModels.ToSboxDirection( normals[i] ),
					LightmapCoord = new Vector4( colors[i].R, colors[i].G, colors[i].B, 1 ),
				} );

			// Godot fronts are clockwise, s&box's counter-clockwise.
			var indices = new List<int>( part.Indices.Length );
			for ( var t = 0; t + 2 < part.Indices.Length; t += 3 )
			{
				indices.Add( part.Indices[t] );
				indices.Add( part.Indices[t + 2] );
				indices.Add( part.Indices[t + 1] );
			}

			var mesh = new Mesh( FishMaterial );
			mesh.CreateVertexBuffer( vertices.Count, vertices );
			mesh.CreateIndexBuffer( indices.Count, indices );
			mesh.Bounds = BBox.FromPoints( vertices.Select( v => v.Position ) );
			builder.AddMesh( mesh );
			any = true;
		}
		return any ? builder.Create() : null;
	}
}

sealed class FishModelLoader( string scene ) : ResourceLoader<CrueltySquadMount>
{
	protected override object Load() => Host.BuildFish( scene, Path );
}
