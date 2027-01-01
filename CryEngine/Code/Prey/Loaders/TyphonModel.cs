using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;
using Prey.Archives;
using Prey.Formats;
using Numerics = System.Numerics;

namespace Prey;

/// <summary>A creature's model, with its skeleton and the solid parts it falls with.</summary>
internal sealed class TyphonModel( CreatureKind kind ) : ResourceLoader<PreyGameMount>
{
	[StructLayout( LayoutKind.Sequential )]
	internal struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector4 TexCoord0;
		[VertexLayout.TexCoord] public Vector4 TexCoord1;
		[VertexLayout.Color] public Color32 Color;
		[VertexLayout.BlendIndices] public Color32 Bones;
		[VertexLayout.BlendWeight] public Color32 Weights;
	}

	protected override async Task<object> LoadAsync()
	{
		var source = Host.GetSource( kind );
		var host = Host;
		if ( ThreadSafe.IsMainThread )
			return Create( host, source );

		// Making the textures takes the longest
		foreach ( var task in source.Materials.Select( x => GameTask.RunInThreadAsync( () => host.PrepareMaterial( x ) ) ).ToArray() )
			await task;
		await GameTask.MainThread();
		return Create( host, source );
	}

	object Create( PreyGameMount host, TyphonSource source )
	{
		var builder = Model.Builder.WithName( Path );
		for ( int i = 0; i < source.Names.Length; i++ )
			builder.AddBone( source.Names[i], source.Bind[i].Position, source.Bind[i].Rotation, source.Parents[i] < 0 ? null : source.Names[source.Parents[i]] );

		for ( int lod = 0; lod < source.Lods.Length; lod++ )
		{
			foreach ( var part in source.Lods[lod] )
			{
				var mesh = new Mesh( Material.Load( host.MaterialUri( part.Material ) ), MeshPrimitiveType.Triangles );
				mesh.CreateVertexBuffer( part.Vertices.Length, part.Vertices.AsSpan() );
				mesh.CreateIndexBuffer( part.Indices.Length, part.Indices.AsSpan() );
				mesh.Bounds = part.Bounds;
				if ( part.Group is null )
					builder.AddMesh( mesh, lod );
				else
					builder.AddMesh( mesh, lod, part.Group, part.Choice );
			}

			if ( lod > 0 )
				builder.WithLodDistance( lod, source.Bounds.Size.Length * 5 * lod );
		}

		// Its arms may reach far out of how it stands at rest
		builder.WithViewBounds( source.Bounds.Grow( source.Bounds.Size.Length * 0.35f ) );
		TyphonRagdoll.Add( builder, source );
		return builder.Create();
	}
}

/// <summary>Which of the game's materials: a file, and the number of one in there.</summary>
internal readonly record struct MaterialKey( string File, int Index )
{
	public string Name => $"{File.Substring( File.LastIndexOf( '/' ) + 1 ).Split( '.' )[0]}_{Index}".ToLowerInvariant();
}

/// <summary>What of a model has one material.</summary>
internal sealed record ModelPart( MaterialKey Material, TyphonModel.Vertex[] Vertices, int[] Indices, BBox Bounds )
{
	/// <summary>It's only there in one state of a robot, such as when that's damaged.</summary>
	public string Group { get; init; }
	public int Choice { get; init; }
}

/// <summary>A creature's model as read from the game, ready to be made into resources. Safe to use from any thread.</summary>
internal sealed class TyphonSource
{
	public CreatureKind Kind { get; }
	public RigSource Rig { get; }

	/// <summary>Its bones: those of the rig, and after them the ones that only a face has.</summary>
	public string[] Names { get; private set; }
	public int[] Parents { get; private set; }
	public Transform[] Bind { get; private set; }
	public uint[] Ids { get; private set; }

	public int IndexOf( string bone ) => Rig.IndexOf( bone ) is >= 0 and var its ? its : Array.FindIndex( Names, x => x.Equals( bone, StringComparison.OrdinalIgnoreCase ) );

	/// <summary>A few of the game's people have a part to them that never came with it.</summary>
	static CharacterFile.Skin[] SkinsOf( GameFiles files, CharacterFile character )
		=> character.Skins.Where( x => x.Material is not null && files.Exists( x.Mesh ) && files.Exists( x.Mesh + "m" ) && files.Exists( x.Material ) ).ToArray();

	void AddBones( SkeletonFile.Bone[] bones )
	{
		var (names, parents, bind, ids) = (Names.ToList(), Parents.ToList(), Bind.ToList(), Ids.ToList());
		foreach ( var bone in bones )
		{
			int At( string name ) => names.FindIndex( x => x.Equals( name, StringComparison.OrdinalIgnoreCase ) );
			if ( At( bone.Name ) >= 0 )
				continue;
			int parent = bone.Parent < 0 ? 0 : Math.Max( At( bones[bone.Parent].Name ), 0 );
			names.Add( bone.Name );
			parents.Add( parent );
			ids.Add( bone.Id );
			bind.Add( new Transform( Space.Point( bone.Position ), Space.Turn( bone.Rotation ) ) );
		}
		(Names, Parents, Bind, Ids) = (names.ToArray(), parents.ToArray(), bind.ToArray(), ids.ToArray());
	}

	/// <summary>The whole model, from close by to far away.</summary>
	public ModelPart[][] Lods { get; }
	public MaterialKey[] Materials { get; }
	public BBox Bounds { get; }

	/// <summary>The states that parts of it come in, in the order that the model has them, which is what its mask of body groups goes by.</summary>
	public (string Group, int Choice)[] States { get; }

	public TyphonSource( GameFiles files, CreatureKind kind, RigSource rig )
	{
		(Kind, Rig) = (kind, rig);
		var character = CharacterFile.Read( files.Read, kind.CharacterPath, kind.Rig.IsRobot );
		(Names, Parents, Bind, Ids) = (rig.Names, rig.Parents, rig.Bind, rig.Ids);
		var skins = SkinsOf( files, character );
		if ( kind.Rig.IsPerson )
		{
			foreach ( var skin in skins )
				AddBones( SkeletonFile.Read( files.Read( skin.Mesh ) ).Bones );
		}
		var materials = skins.Select( x => x.Material ).Distinct( StringComparer.OrdinalIgnoreCase )
			.ToDictionary( x => x, x => MaterialFile.Read( files.Read( x ), x ), StringComparer.OrdinalIgnoreCase );

		var lods = new List<ModelPart[]>();
		for ( int lod = 0; lod < 3; lod++ )
		{
			var parts = new List<ModelPart>();
			bool any = false;
			foreach ( var skin in skins )
			{
				// What has nothing simpler stays as it is
				var path = skin.Mesh;
				if ( lod > 0 && Simpler( files, skin.Mesh, lod ) is { } simpler )
					(path, any) = (simpler, true);
				int before = parts.Count;
				AddParts( parts, files, path, skin.Material, materials[skin.Material] );
				for ( int i = before; i < parts.Count && skin.Group is not null; i++ )
					parts[i] = parts[i] with { Group = skin.Group, Choice = skin.Choice };
			}
			foreach ( var fitting in kind.Fittings )
				AddFitting( parts, files, character, fitting );
			if ( lod > 0 && !any )
				break;
			lods.Add( parts.ToArray() );
		}

		Lods = lods.ToArray();
		Materials = Lods.SelectMany( x => x ).Select( x => x.Material ).Distinct().ToArray();
		States = Lods.SelectMany( x => x ).Where( x => x.Group is not null ).Select( x => (x.Group, x.Choice) ).Distinct().ToArray();
		var bounds = Lods[0][0].Bounds;
		foreach ( var part in Lods[0] )
			bounds = bounds.AddBBox( part.Bounds );
		Bounds = bounds;
	}

	/// <summary>The same for those who share most of what they have on, with what has been read of that already.</summary>
	public static IEnumerable<MaterialKey> MaterialsOf( GameFiles files, CreatureKind kind, Dictionary<string, MaterialKey[]> known )
	{
		foreach ( var file in CharacterFile.Read( files.Read, kind.CharacterPath ).Skins.Select( x => x.Material ).Where( x => x is not null ) )
		{
			if ( known.ContainsKey( file ) )
				continue;
			var materials = files.Exists( file ) ? MaterialFile.Read( files.Read( file ), file ) : Array.Empty<MaterialFile>();
			known[file] = Enumerable.Range( 0, materials.Length ).Where( x => materials[x].Drawn ).Select( x => new MaterialKey( file, x ) ).ToArray();
			foreach ( var key in known[file] )
				yield return key;
		}
	}

	/// <summary>Every material that a kind may have on it, without reading its model.</summary>
	public static IEnumerable<MaterialKey> MaterialsOf( GameFiles files, CreatureKind kind )
	{
		foreach ( var file in SkinsOf( files, CharacterFile.Read( files.Read, kind.CharacterPath, kind.Rig.IsRobot ) ).Select( x => x.Material ).Distinct( StringComparer.OrdinalIgnoreCase ) )
		{
			var materials = MaterialFile.Read( files.Read( file ), file );
			for ( int i = 0; i < materials.Length; i++ )
			{
				if ( materials[i].Drawn || materials[i].IsShell )
					yield return new MaterialKey( file, i );
			}
		}
		foreach ( var key in kind.LooseKeys.Where( x => files.Exists( x.File ) ) )
			yield return key;
	}

	static string Simpler( GameFiles files, string mesh, int lod )
	{
		for ( ; lod > 0; lod-- )
		{
			var path = $"{mesh.Substring( 0, mesh.LastIndexOf( '.' ) )}_lod{lod}.skin";
			if ( files.Exists( path ) && files.Exists( path + "m" ) )
				return path;
		}
		return null;
	}

	/// <summary>A solid part that sits on one bone.</summary>
	void AddFitting( List<ModelPart> parts, GameFiles files, CharacterFile character, Fitting fitting )
	{
		if ( files.Read( fitting.Mesh ) is not { } data || !character.Places.TryGetValue( fitting.Place, out var place ) || Rig.IndexOf( place.Bone ) is var bone && bone < 0 )
			return;

		var skin = SkinFile.Read( data );
		var at = new Transform( Space.Point( place.Position ), Space.Turn( place.Rotation ) );
		if ( place.Relative )
			at = Rig.Bind[bone].ToWorld( at );
		foreach ( var part in skin.Parts )
		{
			if ( part.IndexCount == 0 )
				continue;
			var vertices = new TyphonModel.Vertex[part.VertexCount];
			for ( int i = 0; i < vertices.Length; i++ )
			{
				ref readonly var from = ref skin.Vertices[part.FirstVertex + i];
				vertices[i] = new TyphonModel.Vertex
				{
					Position = at.PointToWorld( Space.Point( from.Position ) ),
					Normal = (at.Rotation * Space.Direction( from.Normal )).Normal,
					Tangent = new Vector4( (at.Rotation * Space.Direction( from.Tangent )).Normal, from.Side ),
					TexCoord0 = new Vector4( from.Uv.X, from.Uv.Y, 0, 0 ),
					TexCoord1 = new Vector4( from.Uv.X, from.Uv.Y, 0, 0 ),
					Color = new Color32( 255, 255, 255, 255 ),
					Bones = new Color32( (byte)bone, 0, 0, 0 ),
					Weights = new Color32( 255, 0, 0, 0 ),
				};
			}
			var indices = Enumerable.Range( part.FirstIndex, part.IndexCount ).Select( x => skin.Indices[x] - part.FirstVertex ).ToArray();
			var bounds = BBox.FromPositionAndSize( vertices[0].Position, 0 );
			foreach ( var vertex in vertices )
				bounds = bounds.AddPoint( vertex.Position );
			parts.Add( new ModelPart( new MaterialKey( fitting.Material, 0 ), vertices, indices, bounds ) );
		}
	}

	void AddParts( List<ModelPart> parts, GameFiles files, string path, string materialFile, MaterialFile[] materials )
	{
		var skin = SkinFile.Read( files.Read( path + "m" ) );
		// A mesh counts bones its own way, and the skeleton knows them by name
		var bones = SkeletonFile.Read( files.Read( path ) ).Bones.Select( x => Math.Max( IndexOf( x.Name ), 0 ) ).ToArray();

		foreach ( var part in skin.Parts )
		{
			if ( part.IndexCount == 0 || part.Material >= materials.Length || !(materials[part.Material].Drawn || materials[part.Material].IsShell) )
				continue;

			var glow = TyphonMaterial.Glows( materials[part.Material] ) && materials[part.Material].Glow is { } own ? own : new MaterialFile.Map( null, 1, 1, 0, 0 );
			// Its black core is a plain wide box at the foot, which would only hide the strands there
			bool core = materials[part.Material].Shader.Equals( "ArkEmissive", StringComparison.OrdinalIgnoreCase );
			var indices = new List<int>( part.IndexCount );
			for ( int i = part.FirstIndex; i + 2 < part.FirstIndex + part.IndexCount; i += 3 )
			{
				int a = skin.Indices[i], b = skin.Indices[i + 1], c = skin.Indices[i + 2];
				if ( Rig.Straight is not null && !(Kept( a ) && Kept( b ) && Kept( c )) )
					continue;
				indices.Add( a - part.FirstVertex );
				indices.Add( b - part.FirstVertex );
				indices.Add( c - part.FirstVertex );
			}
			bool Kept( int vertex ) => TentacleBend.Kept( skin.Vertices[vertex].Position.Y ) && !(core && skin.Vertices[vertex].Position.Y < TentacleBend.RestStart);
			if ( indices.Count == 0 )
				continue;

			var vertices = new TyphonModel.Vertex[part.VertexCount];
			for ( int i = 0; i < vertices.Length; i++ )
			{
				ref readonly var from = ref skin.Vertices[part.FirstVertex + i];
				var (position, normal, tangent) = (from.Position, from.Normal, from.Tangent);
				if ( Rig.Straight is not null )
				{
					// To how it stands at rest here, from how it lies in the game
					var (moved, turn) = TentacleBend.At( TentacleBend.Sway, 0, Math.Clamp( position.Y, 0, 50 ) );
					position = moved + Numerics.Vector3.Transform( new Numerics.Vector3( position.X, position.Y - Math.Clamp( position.Y, 0, 50 ), position.Z ) * TentacleBend.Girth( position.Y ), turn );
					normal = Numerics.Vector3.Transform( normal, turn );
					tangent = Numerics.Vector3.Transform( tangent, turn );
				}

				vertices[i] = new TyphonModel.Vertex
				{
					Position = Space.Point( position ),
					Normal = Space.Direction( normal ).Normal,
					Tangent = new Vector4( Space.Direction( tangent ).Normal, from.Side ),
					TexCoord0 = new Vector4( from.Uv.X, from.Uv.Y, 0, 0 ),
					// The glow repeats at its own rate, which the shader takes from here
					TexCoord1 = new Vector4( from.Uv.X * glow.TileU, from.Uv.Y * glow.TileV, 0, 0 ),
					Color = new Color32( 255, 255, 255, 255 ),
					Bones = new Color32( (byte)bones[from.Bone0], (byte)bones[from.Bone1], (byte)bones[from.Bone2], (byte)bones[from.Bone3] ),
					Weights = new Color32( from.Weight0, from.Weight1, from.Weight2, from.Weight3 ),
				};
			}

			var bounds = BBox.FromPositionAndSize( vertices[indices[0]].Position, 0 );
			foreach ( int index in indices )
				bounds = bounds.AddPoint( vertices[index].Position );
			// A shell around it is no part of what falls
			parts.Add( new ModelPart( new MaterialKey( materialFile, part.Material ), vertices, indices.ToArray(), bounds ) { Choice = materials[part.Material].IsShell ? 1 : 0 } );
		}
	}
}
