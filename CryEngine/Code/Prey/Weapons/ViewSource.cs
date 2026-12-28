using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Sandbox;
using Prey.Archives;
using Prey.Formats;

namespace Prey;

/// <summary>
/// A weapon as whoever holds it sees it, as read from the game: Morgan's arms with it in their hands, all on one skeleton,
/// and what they do with it. Safe to use from any thread.
/// </summary>
internal sealed class ViewSource
{
	const string Male = "animations/characters/player/male/", Moving = Male + "1p/", Own = "animations/weapons/";
	const string Skeleton = "objects/characters/player/player.chr", Arms = "objects/characters/player/male/player1p_male01_arms";
	const string Standing = Moving + "idlebase/1p_idlebase_leftfootup_forward.caf";

	/// <summary>What stands still, and goes round.</summary>
	public const string Idle = "idle", Walk = "walk", Run = "run", Sprint = "sprint";

	readonly GameFiles files;
	public WeaponKind Kind { get; }

	/// <summary>A parent always comes before its children.</summary>
	public string[] Names { get; private set; }
	public int[] Parents { get; private set; }
	public Transform[] Bind { get; private set; }
	public Transform[] Local { get; private set; }
	readonly uint[] ids;

	/// <summary>How many of the bones are the arms', and where each weapon's begin.</summary>
	readonly int arms;
	readonly int[] begins;
	readonly int each;

	public ModelPart[] Parts { get; }
	public MaterialKey[] Materials { get; }

	/// <summary>Where the eyes are, with it held.</summary>
	public Vector3 Eye { get; }

	/// <summary>Which bone its muzzle is on, and where on that.</summary>
	public (string Bone, Transform At) Muzzle { get; }

	/// <summary>How it's held, and how arms are that hold nothing.</summary>
	readonly Transform[] held, empty;

	static (string Mesh, string Material) SkinOf( GameFiles files, WeaponKind kind )
	{
		if ( kind.Skin is { } own && files.Exists( own.Mesh ) && files.Exists( own.Material ) )
			return own;
		var skin = CharacterFile.Read( files.Read, kind.Character ).Skins[0];
		return (skin.Mesh, skin.Material);
	}

	public static bool IsThere( GameFiles files, WeaponKind kind ) => files.Exists( kind.Character ) && files.Exists( Skeleton ) && files.Exists( Arms + ".skin" ) && files.Exists( Arms + ".skinm" );

	/// <summary>Every material there is on it, and on the arms.</summary>
	public static IEnumerable<MaterialKey> MaterialsOf( GameFiles files, WeaponKind kind )
	{
		foreach ( var file in new[] { SkinOf( files, kind ).Material, Arms + ".mtl" } )
		{
			var materials = MaterialFile.Read( files.Read( file ), file );
			for ( int i = 0; i < materials.Length; i++ )
			{
				if ( Shown( materials[i] ) )
					yield return new MaterialKey( file, i );
			}
		}
	}

	/// <summary>The numbers on a gun's little screen come from the game's own menus, and what lies over arms is blood.</summary>
	static bool Shown( MaterialFile material ) => material.Drawn && !material.Shader.Equals( "Monitor", StringComparison.OrdinalIgnoreCase ) && !material.Name.Contains( "Overlay", StringComparison.OrdinalIgnoreCase );

	public ViewSource( GameFiles files, WeaponKind kind )
	{
		this.files = files;
		Kind = kind;
		var bones = SkeletonFile.Read( files.Read( Skeleton ) ).Bones.ToList();
		// The skin has a few more
		var worn = SkeletonFile.Read( files.Read( Arms + ".skin" ) ).Bones;
		foreach ( var bone in worn )
		{
			if ( bones.Any( x => x.Name.Equals( bone.Name, StringComparison.OrdinalIgnoreCase ) ) )
				continue;
			int parent = bone.Parent < 0 ? 0 : Math.Max( bones.FindIndex( x => x.Name.Equals( worn[bone.Parent].Name, StringComparison.OrdinalIgnoreCase ) ), 0 );
			bones.Add( bone with { Parent = parent } );
		}
		arms = bones.Count;

		var (names, parents, bind, known) = (bones.Select( x => x.Name ).ToList(), bones.Select( x => x.Parent ).ToList(), bones.Select( x => new Transform( Space.Point( x.Position ), Space.Turn( x.Rotation ) ) ).ToList(), bones.Select( x => x.Id ).ToList());
		var its = SkeletonFile.Read( files.Read( CharacterFile.Read( files.Read, kind.Character ).Skeleton ) ).Bones;
		each = its.Length;
		var hands = kind.Both ? new[] { "r_handprop_jnt", "l_handprop_jnt" } : new[] { "r_handprop_jnt" };
		begins = new int[hands.Length];
		for ( int h = 0; h < hands.Length; h++ )
		{
			int hand = bones.FindIndex( x => x.Name.Equals( hands[h], StringComparison.OrdinalIgnoreCase ) );
			begins[h] = names.Count;
			foreach ( var bone in its )
			{
				names.Add( $"weapon{h}_{bone.Name}" );
				parents.Add( bone.Parent < 0 ? hand : begins[h] + bone.Parent );
				bind.Add( bind[hand].ToWorld( new Transform( Space.Point( bone.Position ), Space.Turn( bone.Rotation ) ) ) );
				known.Add( bone.Id );
			}
		}
		(Names, Parents, Bind, ids) = (names.ToArray(), parents.ToArray(), bind.ToArray(), known.ToArray());
		Local = Bind.Select( ( x, i ) => Parents[i] < 0 ? x : Bind[Parents[i]].ToLocal( x ) ).ToArray();

		var parts = new List<ModelPart>();
		AddParts( parts, Arms + ".skin", Arms + ".mtl", worn.Select( x => bones.FindIndex( y => y.Name.Equals( x.Name, StringComparison.OrdinalIgnoreCase ) ) ).ToArray(), Transform.Zero );
		var (mesh, material) = SkinOf( files, kind );
		var skinned = SkeletonFile.Read( files.Read( mesh ) ).Bones.Select( x => Math.Max( Array.FindIndex( its, y => y.Name.Equals( x.Name, StringComparison.OrdinalIgnoreCase ) ), 0 ) ).ToArray();
		for ( int h = 0; h < hands.Length; h++ )
			AddParts( parts, mesh, material, skinned.Select( x => begins[h] + x ).ToArray(), Bind[Parents[begins[h]]] );
		Parts = parts.ToArray();
		Materials = Parts.Select( x => x.Material ).Distinct().ToArray();

		empty = Local.AsSpan().ToArray();
		Lay( empty, Standing, 0, false );
		if ( kind.Idle is { } idle )
			LayIts( empty, idle, 0 );
		held = empty.AsSpan().ToArray();
		Lay( held, $"{Male}idleposes/idleposes_1p_{kind.Pose}.caf", 0, true );
		if ( kind.Grip is not null )
			Lay( held, $"{Male}gripposes/gripposes_1p_{kind.Grip}.caf", 0, true );
		var stands = InModel( held );
		Eye = stands[Math.Max( Array.FindIndex( Names, x => x.Equals( "camera_jnt", StringComparison.OrdinalIgnoreCase ) ), 0 )].Position;

		// It goes by the bone right there: as it's shown stretched, how others are turned isn't to be relied on
		int Find( string name ) => Array.FindIndex( its, x => x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );
		int on = begins[0] + Math.Max( Find( "muzzle_jnt" ) is >= 0 and var tip ? tip : Find( "cog_jnt" ), 0 );
		Muzzle = (Names[on], Bind[on].ToLocal( Bind[Parents[begins[0]]].ToWorld( new Transform( Space.Point( kind.Muzzle ) ) ) ));
	}

	Transform[] InModel( Transform[] local )
	{
		var all = new Transform[local.Length];
		for ( int i = 0; i < all.Length; i++ )
			all[i] = Parents[i] < 0 ? local[i] : all[Parents[i]].ToWorld( local[i] );
		return all;
	}

	void AddParts( List<ModelPart> parts, string mesh, string materialFile, int[] bones, Transform place )
	{
		var materials = MaterialFile.Read( files.Read( materialFile ), materialFile );
		var skin = SkinFile.Read( files.Read( mesh + "m" ) );
		foreach ( var part in skin.Parts )
		{
			if ( part.IndexCount == 0 || part.Material >= materials.Length || !Shown( materials[part.Material] ) )
				continue;
			var glow = TyphonMaterial.Glows( materials[part.Material] ) && materials[part.Material].Glow is { } own ? own : new MaterialFile.Map( null, 1, 1, 0, 0 );
			var vertices = new TyphonModel.Vertex[part.VertexCount];
			var bounds = new BBox();
			for ( int i = 0; i < vertices.Length; i++ )
			{
				ref readonly var from = ref skin.Vertices[part.FirstVertex + i];
				vertices[i] = new TyphonModel.Vertex
				{
					Position = place.PointToWorld( Space.Point( from.Position ) ),
					Normal = (place.Rotation * Space.Direction( from.Normal )).Normal,
					Tangent = new Vector4( (place.Rotation * Space.Direction( from.Tangent )).Normal, from.Side ),
					TexCoord0 = new Vector4( from.Uv.X, from.Uv.Y, 0, 0 ),
					TexCoord1 = new Vector4( from.Uv.X * glow.TileU, from.Uv.Y * glow.TileV, 0, 0 ),
					Color = new Color32( 255, 255, 255, 255 ),
					Bones = new Color32( (byte)Math.Max( bones[from.Bone0], 0 ), (byte)Math.Max( bones[from.Bone1], 0 ), (byte)Math.Max( bones[from.Bone2], 0 ), (byte)Math.Max( bones[from.Bone3], 0 ) ),
					Weights = new Color32( from.Weight0, from.Weight1, from.Weight2, from.Weight3 ),
				};
				bounds = i == 0 ? BBox.FromPositionAndSize( vertices[0].Position, 0 ) : bounds.AddPoint( vertices[i].Position );
			}
			var indices = Enumerable.Range( part.FirstIndex, part.IndexCount ).Select( x => skin.Indices[x] - part.FirstVertex ).ToArray();
			parts.Add( new ModelPart( new MaterialKey( materialFile, part.Material ), vertices, indices, bounds ) );
		}
	}

	/// <summary>Has the arms be as they are at some moment of an animation, or adds that to how they are.</summary>
	void Lay( Transform[] pose, string path, float frame, bool adds )
	{
		if ( files.Read( path ) is { } data )
			Lay( pose, ClipFile.Read( data ), frame, adds, 0, arms );
	}

	void Lay( Transform[] pose, ClipFile clip, float frame, bool adds, int first, int count )
	{
		for ( int i = first; i < first + count; i++ )
		{
			if ( clip.Tracks.GetValueOrDefault( ids[i] ) is not { } track )
				continue;
			if ( track.Moves )
				pose[i].Position = Space.Point( track.PositionAt( clip.Start + frame ) ) + (adds ? pose[i].Position : Vector3.Zero);
			if ( track.Turns )
				pose[i].Rotation = adds ? (Space.Turn( track.RotationAt( clip.Start + frame ) ) * pose[i].Rotation).Normal : Space.Turn( track.RotationAt( clip.Start + frame ) );
		}
	}

	void LayIts( Transform[] pose, string its, float frame )
	{
		if ( files.Read( $"{Own}{its}.caf" ) is not { } data )
			return;
		var clip = ClipFile.Read( data );
		foreach ( int first in begins )
			Lay( pose, clip, frame, false, first, each );
	}

	/// <summary>All that it can be seen doing.</summary>
	public static string[] ClipsOf( WeaponKind kind )
		=> new[] { Idle, kind.Walk is null ? null : Walk, kind.Run is null ? null : Run, kind.Sprint is null ? null : Sprint }.Where( x => x is not null ).Concat( kind.Moves.Select( x => x.Name ) ).ToArray();

	/// <summary>One of those, with every bone in every frame.</summary>
	public ClipSource ReadClip( string name )
	{
		var move = Kind.Find( name );
		var (its, over) = move is not null ? (move.Its, move.Arms) : (Kind.Idle, name switch { Walk => Kind.Walk, Run => Kind.Run, Sprint => Kind.Sprint, _ => null });
		var clip = over is not null && files.Read( $"{Moving}{over}.caf" ) is { } data ? ClipFile.Read( data ) : null;
		var its2 = its is not null && files.Read( $"{Own}{its}.caf" ) is { } other ? ClipFile.Read( other ) : null;
		// What goes round takes as long as the arms do
		int count = move is null && clip is not null ? clip.FrameCount : Math.Max( Math.Max( clip?.FrameCount ?? 1, its2?.FrameCount ?? 1 ), 2 );
		var frames = new Transform[count][];
		for ( int f = 0; f < count; f++ )
		{
			var pose = frames[f] = (move?.Whole == true ? empty : held).AsSpan().ToArray();
			if ( clip is not null )
				Lay( pose, clip, Math.Min( f, clip.FrameCount - 1 ), true, 0, arms );
			if ( its2 is not null )
			{
				foreach ( int first in begins )
					Lay( pose, its2, move is null ? f % its2.FrameCount : Math.Min( f, its2.FrameCount - 1 ), false, first, each );
			}
			// It's out of sight from there on
			if ( move?.LetsGo is { } gone && f / (clip?.FrameRate ?? 30) > gone )
				pose[begins[0]].Position += Vector3.Backward * 200;
			// Those have no weight to them
			pose[0] = held[0];
		}
		return new ClipSource( name, clip?.FrameRate ?? its2?.FrameRate ?? 30, frames, Enumerable.Repeat( new Transform( Vector3.Zero, Rotation.Identity ), count ).ToArray() );
	}

	/// <summary>How long each of a weapon's moves takes, which is quicker to find out than all else.</summary>
	public static Dictionary<string, float> ReadLengths( GameFiles files, WeaponKind kind )
	{
		float LengthOf( string path ) => path is not null && files.Read( path ) is { } data ? ClipFile.Read( data ).Length : 0;
		return kind.Moves.ToDictionary( x => x.Name, x => MathF.Max( LengthOf( $"{Moving}{x.Arms}.caf" ), LengthOf( x.Its is null ? null : $"{Own}{x.Its}.caf" ) ) );
	}

	/// <summary>The weapon alone, as it lies around or is in somebody's hand: gripped at the middle of everything, and pointing ahead.</summary>
	public static ModelPart[] ReadAlone( GameFiles files, WeaponKind kind )
	{
		var (mesh, materialFile) = SkinOf( files, kind );
		var materials = MaterialFile.Read( files.Read( materialFile ), materialFile );
		var skin = SkinFile.Read( files.Read( mesh + "m" ) );
		var parts = new List<ModelPart>();
		foreach ( var part in skin.Parts )
		{
			if ( part.IndexCount == 0 || part.Material >= materials.Length || !Shown( materials[part.Material] ) )
				continue;
			var glow = TyphonMaterial.Glows( materials[part.Material] ) && materials[part.Material].Glow is { } own ? own : new MaterialFile.Map( null, 1, 1, 0, 0 );
			var vertices = Enumerable.Range( part.FirstVertex, part.VertexCount ).Select( i => skin.Vertices[i] ).Select( x => new TyphonModel.Vertex
			{
				Position = Space.Point( x.Position ), Normal = Space.Direction( x.Normal ).Normal, Tangent = new Vector4( Space.Direction( x.Tangent ).Normal, x.Side ),
				TexCoord0 = new Vector4( x.Uv.X, x.Uv.Y, 0, 0 ), TexCoord1 = new Vector4( x.Uv.X * glow.TileU, x.Uv.Y * glow.TileV, 0, 0 ), Color = new Color32( 255, 255, 255, 255 ),
			} ).ToArray();
			parts.Add( new ModelPart( new MaterialKey( materialFile, part.Material ), vertices, Enumerable.Range( part.FirstIndex, part.IndexCount ).Select( x => skin.Indices[x] - part.FirstVertex ).ToArray(), BBox.FromPoints( vertices.Select( x => x.Position ) ) ) );
		}
		return parts.ToArray();
	}

	/// <summary>A vertex of something that doesn't bend.</summary>
	[StructLayout( LayoutKind.Sequential )]
	internal struct Plain
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector4 TexCoord0;
		[VertexLayout.TexCoord] public Vector4 TexCoord1;
		[VertexLayout.Color] public Color32 Color;
	}
}
