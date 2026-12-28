using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Sandbox;
using Prey.Formats;

namespace Prey.Maps;

/// <summary>One of the station's models, and what it's covered in when that isn't its own material.</summary>
internal readonly record struct ModelKey( string Model, string Material );

/// <summary>The station's models. Made as they're needed, and shared by every map.</summary>
internal sealed class StationModels( PreyGameMount host, StationMaterials materials )
{
	public StationMaterials Materials => materials;

	[StructLayout( LayoutKind.Sequential )]
	internal struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector4 TexCoord;
		[VertexLayout.Color] public Color32 Color;
	}

	internal sealed record Part( int Material, Vertex[] Vertices, int[] Indices, BBox Bounds );
	sealed record Shape( Vector3[] Points, float Radius, int[] Triangles );
	sealed record Prepared( string Material, Part[] Parts, Shape[] Shapes );

	readonly ConcurrentDictionary<string, Lazy<Prepared>> prepared = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<ModelKey, Model> made = new();
	readonly HashSet<ModelKey> blending = new();

	/// <summary>Has a model be one that isn't from a file. Any thread.</summary>
	public void Provide( ModelKey key, Vertex[] vertices, int[] indices, bool solid )
	{
		var points = vertices.Select( x => x.Position ).ToArray();
		var ready = new Prepared( key.Material, new[] { new Part( 0, vertices, indices, BBox.FromPoints( points ) ) }, solid ? new[] { new Shape( points, 0, indices ) } : Array.Empty<Shape>() );
		prepared[key.Model] = new Lazy<Prepared>( () => ready );
	}

	/// <summary>How large one is that has been read, or null when there's nothing to it. Any thread.</summary>
	public BBox? SizeOf( ModelKey key )
	{
		if ( !prepared.TryGetValue( key.Model, out var ready ) || ready.Value is not { } its )
			return null;
		var points = its.Parts.SelectMany( x => new[] { x.Bounds.Mins, x.Bounds.Maxs } ).Concat( its.Shapes.SelectMany( x => x.Points ) ).ToArray();
		return points.Length == 0 ? null : BBox.FromPoints( points );
	}

	/// <summary>How large each is that's solid of one that has been read. Any thread.</summary>
	public BBox[] SolidsOf( ModelKey key ) => prepared.TryGetValue( key.Model, out var ready ) && ready.Value is { } its
		? its.Shapes.Where( x => x.Points.Length > 0 ).Select( x => BBox.FromPoints( x.Points ) ).ToArray() : Array.Empty<BBox>();

	/// <summary>Reads a model and the textures it needs. A level's own models come out of its own archive. Any thread.</summary>
	/// <param name="path">What the model goes by, which has the level's name in it for one of a level's own.</param>
	public void Prepare( ModelKey key, Func<string, byte[]> own )
	{
		var ready = prepared.GetOrAdd( key.Model, path => new Lazy<Prepared>( () => ReadNow( path, own ) ) ).Value;
		if ( ready is null )
			return;
		var material = key.Material ?? ready.Material;
		foreach ( var part in ready.Parts )
			materials.Prepare( material, part.Material );
	}

	Prepared ReadNow( string path, Func<string, byte[]> own )
	{
		try
		{
			int mark = path.IndexOf( "|", StringComparison.Ordinal );
			var data = mark < 0 ? host.Files.Read( path ) : own?.Invoke( path.Substring( mark + 1 ) );
			if ( data is null )
				return null;
			var file = StaticFile.Read( data, path.EndsWith( ".cga", StringComparison.OrdinalIgnoreCase ) );
			var parts = file.Pieces.Select( piece =>
			{
				var vertices = new Vertex[piece.Vertices.Length];
				var bounds = BBox.FromPositionAndSize( Space.Point( piece.Vertices[0].Position ), 0 );
				for ( int i = 0; i < vertices.Length; i++ )
				{
					ref var from = ref piece.Vertices[i];
					vertices[i] = new Vertex
					{
						Position = Space.Point( from.Position ),
						Normal = Space.Direction( from.Normal ),
						Tangent = new Vector4( Space.Direction( from.Tangent ), from.Side ),
						TexCoord = new Vector4( from.Uv.X, from.Uv.Y, 0, 0 ),
						Color = new Color32( 255, 255, 255, 255 ),
					};
					bounds = bounds.AddPoint( vertices[i].Position );
				}
				return new Part( piece.Material, vertices, piece.Indices, bounds );
			} ).ToArray();
			var shapes = file.Solids.Select( solid => new Shape( solid.Points.Select( Space.Point ).ToArray(), solid.Radius * Space.Metre, solid.Triangles ) ).ToArray();
			return new Prepared( materials.Find( file.Material, path.Substring( path.IndexOf( '|' ) + 1 ) ), parts, shapes );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Prey: couldn't read {path}: {e.Message}" );
			return null;
		}
	}

	/// <summary>Main thread only. Null for one that has nothing to it.</summary>
	public Model Get( ModelKey key )
	{
		if ( made.TryGetValue( key, out var known ) && (known is null || !known.IsError) )
			return known;
		return made[key] = prepared.TryGetValue( key.Model, out var ready ) && ready.Value is { } its ? Create( key, its ) : null;
	}

	readonly Dictionary<ModelKey, Model> loose = new();

	/// <summary>
	/// The same for one that can be thrown about, which has a weight and is solid in a way that physics can move: as the hulls of what's
	/// solid of it. Null until it's been prepared. Main thread only.
	/// </summary>
	public Model GetLoose( ModelKey key )
	{
		if ( loose.TryGetValue( key, out var known ) && known is { IsError: false } )
			return known;
		if ( !prepared.TryGetValue( key.Model, out var ready ) || ready.Value is not { } its || PropKind.Of( key.Model ) is not { } kind )
			return null;
		var material = key.Material ?? its.Material;
		var builder = Model.Builder.WithName( key.Material is null || key.Material.Equals( its.Material, StringComparison.OrdinalIgnoreCase ) ? kind.Uri : $"mount://{PreyGameMount.Id}/station/loose/{key.Model}|{key.Material}.vmdl" );
		if ( Draw( builder, material, its.Parts ) == 0 )
			return null;
		const float thin = 0.6f;
		bool any = false;
		foreach ( var shape in its.Shapes )
		{
			if ( shape.Radius > 0 && shape.Points.Length == 1 )
				builder.AddCollisionSphere( shape.Radius, shape.Points[0] );
			else if ( shape.Radius > 0 )
				builder.AddCollisionCapsule( shape.Points[0], shape.Points[1], shape.Radius );
			else if ( shape.Points.Length > 0 && BBox.FromPoints( shape.Points ) is var size && MathF.Min( size.Size.x, MathF.Min( size.Size.y, size.Size.z ) ) >= thin && shape.Points.Length > 3 )
				builder.AddCollisionHull( shape.Points.AsSpan(), Vector3.Zero, Rotation.Identity );
			else
				continue;
			any = true;
		}
		if ( !any )
		{
			// A sheet of paper has to be thicker than it looks to lie on anything, and that's above of where it lies
			var size = its.Parts.Skip( 1 ).Aggregate( its.Parts[0].Bounds, ( x, y ) => x.AddBBox( y.Bounds ) );
			var half = Vector3.Max( size.Size, new Vector3( thin ) ) / 2;
			builder.AddCollisionBox( half, size.Center.WithZ( size.Mins.z + half.z ), Rotation.Identity );
		}
		return loose[key] = builder.WithMass( kind.Mass ).WithSurface( kind.Surface ).Create();
	}

	readonly Dictionary<ModelKey, Model> breakable = new();

	/// <summary>The same for one that can be smashed. It's as solid as it looks, which isn't what the game has for it. Main thread only.</summary>
	public Model GetBreakable( ModelKey key )
	{
		if ( breakable.TryGetValue( key, out var known ) && known is { IsError: false } )
			return known;
		if ( !prepared.TryGetValue( key.Model, out var ready ) || ready.Value is not { Parts.Length: > 0 } its )
			return null;
		var builder = Model.Builder.WithName( $"mount://{PreyGameMount.Id}/station/breakable/{key.Model}{(key.Material is null ? "" : "|" + key.Material)}.vmdl" );
		if ( Draw( builder, key.Material ?? its.Material, its.Parts ) == 0 )
			return null;
		builder.AddCollisionHull( Hull( its.Parts.MaxBy( x => x.Vertices.Length ).Vertices, MostCorners ).AsSpan(), Vector3.Zero, Rotation.Identity );
		return breakable[key] = builder.WithSurface( "ceramic" ).Create();
	}

	/// <summary>The engine leaves out a hull that has more than some forty, without a word. The game's own all have no more than this.</summary>
	const int MostCorners = 32;

	/// <summary>What stands out the furthest on every side, for a hull that isn't made of hundreds of corners.</summary>
	static Vector3[] Hull( Vertex[] vertices, int sides )
	{
		var found = new HashSet<Vector3>();
		for ( int i = 0; i < sides; i++ )
		{
			// Evenly around a ball
			float up = 1 - (i + 0.5f) * 2 / sides, around = i * 2.39996f, out2 = MathF.Sqrt( 1 - up * up );
			var way = new Vector3( MathF.Cos( around ) * out2, MathF.Sin( around ) * out2, up );
			found.Add( vertices.MaxBy( x => x.Position.Dot( way ) ).Position );
		}
		return found.ToArray();
	}

	/// <summary>What gloo comes apart into, from small to large.</summary>
	public static readonly ModelKey[] Shards = { new( "objects/arkeffects/weapons/gloogun/gloogun_brokenchunk_mesh.cgf", null ), new( "objects/arkeffects/weapons/googun/glooball_brokenchunks_00.cgf", null ) };
	Model[] shards;

	/// <summary>Each of those pieces on its own, once they've been prepared. Main thread only.</summary>
	public Model[] GetShards()
	{
		if ( shards is { Length: > 0 } && shards.All( x => x is { IsError: false } ) )
			return shards;
		var made = new List<Model>();
		foreach ( var key in Shards )
		{
			if ( !prepared.TryGetValue( key.Model, out var ready ) || ready.Value is not { } its )
				continue;
			foreach ( var part in its.Parts )
			{
				var builder = Model.Builder.WithName( $"mount://{PreyGameMount.Id}/station/shard_{made.Count}.vmdl" );
				if ( Draw( builder, "objects/arkeffects/weapons/gloogun/glooball_placeable_static_mat_00.mtl", new[] { part } ) > 0 )
					made.Add( builder.AddCollisionHull( Hull( part.Vertices, 24 ).AsSpan(), Vector3.Zero, Rotation.Identity ).WithMass( 2 ).WithSurface( "ceramic" ).Create() );
			}
		}
		return shards = made.ToArray();
	}

	readonly ConcurrentDictionary<string, Lazy<Dictionary<string, System.Numerics.Matrix4x4>>> joints = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Where one of a model's joints is in it, in the game's metres, or null when it has none of that name. Any thread.</summary>
	public System.Numerics.Matrix4x4? JointOf( string model, string joint )
	{
		var all = joints.GetOrAdd( model, path => new Lazy<Dictionary<string, System.Numerics.Matrix4x4>>( () =>
		{
			var found = new Dictionary<string, System.Numerics.Matrix4x4>( StringComparer.OrdinalIgnoreCase );
			try
			{
				if ( path.EndsWith( ".cdf", StringComparison.OrdinalIgnoreCase ) )
				{
					foreach ( var bone in SkeletonFile.Read( host.Files.Read( CharacterFile.Read( host.Files.Read, path ).Skeleton ) ).Bones )
						found.TryAdd( bone.Name, System.Numerics.Matrix4x4.CreateFromQuaternion( bone.Rotation ) * System.Numerics.Matrix4x4.CreateTranslation( bone.Position ) );
				}
				else if ( host.Files.Read( path ) is { } data )
					found = StaticFile.Joints( data );
			}
			catch ( Exception e )
			{
				Log.Warning( $"Prey: couldn't read the joints of {path}: {e.Message}" );
			}
			return found;
		} ) ).Value;
		return all.TryGetValue( joint, out var at ) ? at : null;
	}

	/// <summary>Whether there's something to one that's seen through, once it's been made.</summary>
	public bool Blends( ModelKey key ) => blending.Contains( key );

	Model Create( ModelKey key, Prepared ready )
	{
		var builder = Model.Builder.WithName( $"mount://{PreyGameMount.Id}/station/{key.Model}{(key.Material is null ? "" : "|" + key.Material)}.vmdl" );
		var material = key.Material ?? ready.Material;
		// These keep the game's player or its creatures out of somewhere, and are neither seen nor wanted here
		if ( material?.StartsWith( "materials/special/", StringComparison.OrdinalIgnoreCase ) == true )
			return null;
		int drawn = Draw( builder, material, ready.Parts );
		// Nor are blocks that have been left over from the game's making, which would be walls that nobody can see
		if ( drawn == 0 )
			return null;
		if ( ready.Parts.Any( x => materials.Blends( material, x.Material ) ) )
			blending.Add( key );
		foreach ( var shape in ready.Shapes )
		{
			if ( shape.Triangles is not null )
				builder.AddCollisionMesh( shape.Points.AsSpan(), shape.Triangles.AsSpan() );
			else if ( shape.Radius <= 0 )
				builder.AddCollisionHull( shape.Points.AsSpan(), Vector3.Zero, Rotation.Identity );
			else if ( shape.Points.Length == 1 )
				builder.AddCollisionSphere( shape.Radius, shape.Points[0] );
			else
				builder.AddCollisionCapsule( shape.Points[0], shape.Points[1], shape.Radius );
		}
		return builder.Create();
	}

	/// <summary>Adds the parts to a model that can be seen, and gives how many that is.</summary>
	int Draw( ModelBuilder builder, string material, IEnumerable<Part> parts )
	{
		int drawn = 0;
		foreach ( var part in parts )
		{
			if ( materials.Get( material, part.Material ) is not { } cover )
				continue;
			var vertices = part.Vertices;
			if ( materials.IsOverlay( material, part.Material ) )
			{
				vertices = vertices.AsSpan().ToArray();
				for ( int i = 0; i < vertices.Length; i++ )
					vertices[i].Position += vertices[i].Normal * 0.12f;
			}
			var mesh = new Mesh( cover, MeshPrimitiveType.Triangles );
			mesh.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
			mesh.CreateIndexBuffer( part.Indices.Length, part.Indices.AsSpan() );
			mesh.Bounds = part.Bounds;
			builder.AddMesh( mesh );
			drawn++;
		}
		return drawn;
	}

	readonly ConcurrentDictionary<string, Lazy<DoorSource>> doors = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Model[]> doorModels = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Any thread. Null for one that can't be read.</summary>
	public DoorSource PrepareDoor( string model, string opens, string closes ) => doors.GetOrAdd( $"{model}|{opens}", _ => new Lazy<DoorSource>( () =>
	{
		try
		{
			return DoorSource.Read( host, model, opens, closes );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Prey: couldn't read {model}: {e.Message}" );
			return null;
		}
	} ) ).Value;

	/// <summary>A model for each of a door's pieces. What stays where it is, is solid as it looks. Main thread only.</summary>
	public Model[] GetDoor( string model, string opens, DoorSource source )
	{
		var key = $"{model}|{opens}";
		if ( doorModels.TryGetValue( key, out var known ) )
			return known;
		return doorModels[key] = source.Pieces.Select( ( piece, i ) =>
		{
			var builder = Model.Builder.WithName( $"mount://{PreyGameMount.Id}/station/{key}_{i}.vmdl" );
			int drawn = Draw( builder, piece.Material, piece.Parts );
			foreach ( var part in piece.Parts )
			{
				if ( !source.Moves( piece.Bone ) )
					builder.AddCollisionMesh( part.Vertices.Select( x => x.Position ).ToArray().AsSpan(), part.Indices.AsSpan() );
			}
			return drawn == 0 && source.Moves( piece.Bone ) ? null : builder.Create();
		} ).ToArray();
	}

	/// <summary>Whether any of it is drawn, once it's been made.</summary>
	public bool Shows( ModelKey key ) => prepared.TryGetValue( key.Model, out var ready ) && ready.Value is { } its && its.Parts.Any( x => materials.Get( key.Material ?? its.Material, x.Material ) is not null );

	/// <summary>What only takes up room once everything has been made from it.</summary>
	public void Forget() => prepared.Clear();
}
