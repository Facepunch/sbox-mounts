using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Prey.Formats;

namespace Prey.Maps;

/// <summary>A kind of door as read from the game. Each of its bones moves a solid piece of it, so it's a model a bone.</summary>
internal sealed class DoorSource
{
	/// <param name="Solids">What's solid of it, as the corners of each block, for one that carries whoever stands on it.</param>
	public sealed record Piece( int Bone, string Material, List<StationModels.Part> Parts, BBox Bounds, Vector3[][] Solids );

	public Piece[] Pieces { get; private init; }

	/// <summary>It's walked on, not through: a bridge that comes out from under the floor. All of it is solid where it is, moving or not.</summary>
	public bool Carries { get; private init; }

	/// <summary>How fast its animations go, and where every bone is in each of their frames, in the door.</summary>
	public float Rate { get; private init; }
	public Transform[][] Opening { get; private init; }
	public Transform[][] Closing { get; private init; }

	/// <summary>What moves out of the way as it opens, where that is while it's shut.</summary>
	public BBox? Leaf { get; private init; }

	/// <summary>The same of each of its leaves.</summary>
	public BBox[] Leaves { get; private init; }

	/// <summary>Where each of them is once it's open.</summary>
	public BBox[] Aside { get; private init; }

	/// <summary>Those that shut somebody out, of all that moves. An airlock has arms as well, which fold up in front of its door.</summary>
	static BBox[] LeavesOf( List<BBox> moving )
	{
		static float Wide( BBox box ) => box.Size.y * box.Size.z;
		var flat = moving.Where( x => x.Size.x < MathF.Min( x.Size.y, x.Size.z ) * 0.34f ).ToArray();
		if ( flat.Length == 0 )
			return moving.ToArray();
		float most = flat.Max( Wide ), any = moving.Max( Wide );
		return most < any * 0.25f ? moving.Where( x => Wide( x ) > any * 0.35f ).ToArray() : flat.Where( x => Wide( x ) > most * 0.35f ).ToArray();
	}

	public bool Moves( int bone ) => moves[bone];
	bool[] moves;

	/// <summary>Any thread. Null for one that can't be read.</summary>
	public static DoorSource Read( PreyGameMount host, string model, string opens, string closes )
	{
		var files = host.Files;
		var character = CharacterFile.Read( files.Read, model );
		var bones = SkeletonFile.Read( files.Read( character.Skeleton ) ).Bones;
		var names = bones.Select( x => x.Name ).ToArray();
		var parents = bones.Select( x => x.Parent ).ToArray();
		var bind = bones.Select( x => new Transform( Space.Point( x.Position ), Space.Turn( x.Rotation ) ) ).ToArray();
		var local = bind.Select( ( x, i ) => parents[i] < 0 ? x : bind[parents[i]].ToLocal( x ) ).ToArray();

		bool carries = model.Contains( "/shuttle_bridge", StringComparison.OrdinalIgnoreCase );
		var folder = FolderOf( files.Read, character.Skeleton );
		float rate = 30;
		Transform[][] ReadClip( string name )
		{
			if ( name is null || folder is null || files.Read( $"{folder}/{name}.caf" ) is not { } data )
				return null;
			var clip = ClipFile.Read( data );
			rate = clip.FrameRate;
			var frames = new Transform[clip.FrameCount][];
			for ( int f = 0; f < frames.Length; f++ )
			{
				var pose = frames[f] = new Transform[bones.Count()];
				for ( int i = 0; i < pose.Length; i++ )
				{
					var at = local[i];
					if ( clip.Tracks.TryGetValue( bones[i].Id, out var track ) )
						at = new Transform( track.Moves ? Space.Point( track.PositionAt( clip.Start + f ) ) : at.Position, track.Turns ? Space.Turn( track.RotationAt( clip.Start + f ) ) : at.Rotation );
					pose[i] = parents[i] < 0 ? at : pose[parents[i]].ToWorld( at );
				}
			}
			return frames;
		}

		var opening = ReadClip( opens );
		var closing = ReadClip( closes ) ?? opening?.Reverse().ToArray();
		opening ??= closing?.Reverse().ToArray() ?? new[] { bind };
		closing ??= opening;
		var (shut, open) = (opening[0], opening[^1]);
		var moves = shut.Select( ( x, i ) => x.Position.Distance( open[i].Position ) > 1.5f || x.Rotation.Distance( open[i].Rotation ) > 2 ).ToArray();

		var pieces = new List<Piece>();
		var leaves = new List<BBox>();
		var aside = new List<BBox>();
		foreach ( var skin in character.Skins )
		{
			// Its bones are in one file, and its shape in another beside that
			if ( files.Read( skin.Mesh ) is not { } data || files.Read( skin.Mesh + "m" ) is not { } shape )
				continue;
			var mesh = SkinFile.Read( shape );
			var own = SkeletonFile.Read( data ).Bones.Select( x => Math.Max( Array.FindIndex( names, y => y.Equals( x.Name, StringComparison.OrdinalIgnoreCase ) ), 0 ) ).ToArray();
			int BoneOf( in SkinFile.Vertex v )
			{
				byte most = Math.Max( Math.Max( v.Weight0, v.Weight1 ), Math.Max( v.Weight2, v.Weight3 ) );
				int bone = v.Weight0 == most ? v.Bone0 : v.Weight1 == most ? v.Bone1 : v.Weight2 == most ? v.Bone2 : v.Bone3;
				return bone < own.Length ? own[bone] : 0;
			}

			var byBone = new Dictionary<(int Bone, int Material), (List<StationModels.Vertex> Vertices, List<int> Indices, Dictionary<int, int> Known)>();
			foreach ( var part in mesh.Parts )
			{
				for ( int i = part.FirstIndex; i + 2 < part.FirstIndex + part.IndexCount; i += 3 )
				{
					int bone = BoneOf( mesh.Vertices[mesh.Indices[i]] );
					if ( !byBone.TryGetValue( (bone, part.Material), out var list ) )
						byBone[(bone, part.Material)] = list = (new(), new(), new());
					for ( int k = 0; k < 3; k++ )
					{
						int index = mesh.Indices[i + k];
						if ( !list.Known.TryGetValue( index, out int at ) )
						{
							list.Known[index] = at = list.Vertices.Count;
							ref var v = ref mesh.Vertices[index];
							var rest = bind[bone];
							list.Vertices.Add( new StationModels.Vertex
							{
								Position = rest.PointToLocal( Space.Point( v.Position ) ),
								Normal = rest.NormalToLocal( Space.Direction( v.Normal ) ),
								Tangent = new Vector4( rest.NormalToLocal( Space.Direction( v.Tangent ) ), v.Side ),
								TexCoord = new Vector4( v.Uv.X, v.Uv.Y, 0, 0 ),
								Color = new Color32( 255, 255, 255, 255 ),
							} );
						}
						list.Indices.Add( at );
					}
				}
			}

			var material = host.Station.Materials.Find( skin.Material, skin.Mesh );
			foreach ( var group in byBone.GroupBy( x => x.Key.Bone ) )
			{
				var parts = group.Select( x => new StationModels.Part( x.Key.Material, x.Value.Vertices.ToArray(), x.Value.Indices.ToArray(), BBox.FromPoints( x.Value.Vertices.Select( y => y.Position ) ) ) ).ToList();
				var bounds = parts[0].Bounds;
				foreach ( var part in parts )
				{
					bounds = bounds.AddBBox( part.Bounds );
					host.Station.Materials.Prepare( material, part.Material );
				}
				pieces.Add( new Piece( group.Key, material, parts, bounds, carries ? SolidsOf( parts, shut[group.Key] ) : null ) );
				if ( carries || !moves[group.Key] )
					continue;
				leaves.Add( bounds.Transform( shut[group.Key] ) );
				aside.Add( bounds.Transform( open[group.Key] ) );
			}
		}
		var solid = LeavesOf( leaves );
		return pieces.Count == 0 ? null : new DoorSource { Pieces = pieces.ToArray(), Carries = carries, Rate = rate, Opening = opening, Closing = closing, Leaf = solid.Length == 0 ? null : BBox.FromBoxes( solid ), Leaves = solid, Aside = solid.Select( x => aside[leaves.IndexOf( x )] ).ToArray(), moves = moves };
	}

	/// <summary>
	/// The larger things that a piece of a bridge is put together from, each as a block: its floors, railings and beams.
	/// The struts below it would be walls with nothing to see between them, so they're left out.
	/// </summary>
	/// <param name="flat">Where it is while the bridge lies flat.</param>
	static Vector3[][] SolidsOf( List<StationModels.Part> parts, Transform flat )
	{
		const float least = 1 * Space.Metre, thick = 0.5f * Space.Metre, railing = 1.1f * Space.Metre;
		// What shares a corner is one thing
		var corners = new Dictionary<(int, int, int), int>();
		var one = new List<int>();
		int First( int x )
		{
			while ( one[x] != x )
				x = one[x] = one[one[x]];
			return x;
		}
		int CornerOf( Vector3 at )
		{
			var key = ((int)MathF.Round( at.x * 6 ), (int)MathF.Round( at.y * 6 ), (int)MathF.Round( at.z * 6 ));
			if ( !corners.TryGetValue( key, out int its ) )
			{
				corners[key] = its = one.Count;
				one.Add( its );
			}
			return its;
		}
		var faces = new List<(int Corner, StationModels.Vertex A, StationModels.Vertex B, StationModels.Vertex C)>();
		foreach ( var part in parts )
		{
			for ( int i = 0; i + 2 < part.Indices.Length; i += 3 )
			{
				var (a, b, c) = (part.Vertices[part.Indices[i]], part.Vertices[part.Indices[i + 1]], part.Vertices[part.Indices[i + 2]]);
				int corner = CornerOf( a.Position );
				one[First( CornerOf( b.Position ) )] = First( corner );
				one[First( CornerOf( c.Position ) )] = First( corner );
				faces.Add( (corner, a, b, c) );
			}
		}
		var found = new List<(Vector3[] Corners, bool Floor)>();
		foreach ( var thing in faces.GroupBy( x => First( x.Corner ) ) )
		{
			var points = thing.SelectMany( x => new[] { x.A, x.B, x.C } ).ToArray();
			var size = BBox.FromPoints( points.Select( x => flat.PointToWorld( x.Position ) ) ).Size;
			var sides = new[] { size.x, size.y, size.z }.OrderByDescending( x => x ).ToArray();
			float filled = thing.Sum( x => Vector3.Cross( x.B.Position - x.A.Position, x.C.Position - x.A.Position ).Length / 2 );
			if ( sides[0] > least && sides[2] < thick && (sides[1] < railing || filled > sides[0] * sides[1] * 0.8f) )
			{
				// A floor may only be a sheet, and has to be as thick as something to be solid
				if ( sides[2] < 1 )
					points = points.Concat( points.Select( x => x with { Position = x.Position - x.Normal * 1.5f } ) ).ToArray();
				found.Add( (StationModels.Hull( points, StationModels.MostCorners ), sides[1] >= railing && size.z == sides[2]) );
			}
		}
		// What frames a floor would be a bump on it as a block
		bool walked = found.Any( x => x.Floor );
		return found.Where( x => x.Floor || !walked ).Select( x => x.Corners ).ToArray();
	}

	/// <summary>Where the animations are of a skeleton.</summary>
	static string FolderOf( Func<string, byte[]> read, string skeleton )
	{
		if ( read( skeleton.Substring( 0, skeleton.LastIndexOf( '.' ) ) + ".chrparams" ) is not { } data )
			return null;
		foreach ( var animation in CryXml.Read( data ).Child( "AnimationList" )?.Children ?? new() )
		{
			if ( animation["name"] == "#filepath" )
				return animation["path"]?.Replace( '\\', '/' ).TrimEnd( '/' );
		}
		return null;
	}
}
