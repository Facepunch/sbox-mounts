using Marathon.Formats;
using Marathon.Game;

namespace Marathon;

/// <summary>
/// Builds a skinned s&amp;box model from a gear model that is bound to a skeleton (runner bodies,
/// which first person also uses: there is no separate arms model). The bones come from the gear
/// part that owns the model. Skin weights (see docs/animation-format.md):
/// position.w &lt; 2048 is a single bone; 2048..4095 is a two-bone blend at skin entry
/// (w-2048)*8 + v%8; negative is a four-bone blend at entries (-w-2048)*8 + (v%4)*2 and +1.
/// Each skin entry is { bone0, bone1, weight0, weight1 } with weights out of 255.
/// Guns are built the same way on their own skeletons, so their magazines, bolts and belts move.
/// </summary>
/// <param name="armsOnly">Keep only what hangs off the upper arms: the first-person view of a runner body.</param>
/// <param name="look">Which of its looks an enemy wears.</param>
/// <param name="owner">The gear part that lists those looks.</param>
/// <param name="pieces">Models worn with it (a runner's head and hair), each on a skeleton of its own whose bones go by the same names; 0 if it has none.</param>
/// <param name="enemy">Show only the parts of an unhurt enemy, in the version of this name (0: the fullest), and lift markings further, as they are seen from further off.</param>
internal sealed class BodyModelLoader( uint modelHash, uint partHash, bool armsOnly = false, int look = 0, uint owner = 0, uint? enemy = null, (uint Model, uint Skeleton)[] pieces = null ) : ResourceLoader<MarathonMount>
{
	const float Scale = 39.37f;

	public static string BoneName( TigerSkeleton s, int i ) => HumanBones.Name( s.NameHash[i] ) ?? $"b{i:D2}_{s.NameHash[i]:x8}";

	/// <summary>What each bone of a body carries, in the bone's own space, by the body: see <see cref="Game.EnemyFall"/>.</summary>
	static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, BBox?[]> _carried = new();
	public static BBox?[] CarriedBy( uint body ) => _carried.GetValueOrDefault( body );

	protected override object Load()
	{
		var mount = Host;
		var model = GearModel.Read( mount.ReadTag( modelHash ) );
		var skeleton = TigerSkeleton.Read( mount.ReadTag( partHash ) );
		var builder = Model.Builder.WithName( Path );

		if ( skeleton is null ) Log.Warning( $"Marathon: {Path}: no skeleton in part {partHash:x8}" );

		// What each bone carries, in the bone's own space. The engine culls by these; without them
		// a bone counts as a point and the model vanishes while part of it is still on screen.
		var carried = new BBox?[skeleton?.Count ?? 1];
		void Carry( int bone, byte weight, Vector3 position )
		{
			if ( weight == 0 || skeleton is null || bone >= carried.Length ) return;
			var local = skeleton.ModelRotation[bone].Inverse * (position - skeleton.ModelPosition[bone] * Scale);
			carried[bone] = carried[bone] is { } box ? box.AddPoint( local ) : new BBox( local, local );
		}

		var arm = armsOnly ? ArmBones( skeleton ) : null;
		var materials = new Dictionary<(uint Hash, int Paint), Material>();
		var worn = (pieces ?? []).Select( x => x.Model );
		mount.PrepareModels( worn.Select( x => (x, 0, 0u, enemy) ).Prepend( (modelHash, look, owner, enemy) ).ToArray() );
		Add( modelHash, model, look, owner, null );
		foreach ( var (piece, rig) in pieces ?? [] )
			if ( mount.ReadTag( piece ) is { } data && GearModel.Read( data ) is { } extra ) Add( piece, extra, 0, 0, Joints( mount, skeleton, data, extra, rig ) );

		void Add( uint modelHash, GearModel model, int look, uint owner, int[] joints )
		{
			// A model with a single bone (every gun's default model) isn't skinned: its vertices carry no bone.
			var header = mount.ReadTag( modelHash );
			bool rigid = header.Length >= 0x9C && BitConverter.ToUInt32( header, 0x98 ) <= 1;
			var owned = mount.OwnedMaterials( modelHash, look, owner );
			var hidden = enemy is { } version ? mount.HiddenGroups( modelHash, model, owner, version ) : [];
			foreach ( var mesh in model.Meshes )
			{
				var vb0Header = mount.ReadTag( mesh.VertexBuffers[0] );
				if ( vb0Header is null || BufferHeader.VertexStride( vb0Header ) != 24 ) continue;
				var vb0 = mount.ReadTagData( mesh.VertexBuffers[0] );
				var uvHeader = mesh.VertexBuffers[1] != 0xFFFFFFFF ? mount.ReadTag( mesh.VertexBuffers[1] ) : null;
				var uvs = uvHeader is not null && BufferHeader.VertexStride( uvHeader ) == 4 ? mount.ReadTagData( mesh.VertexBuffers[1] ) : null;
				var skin = mesh.SkinBuffer != 0xFFFFFFFF && mesh.SkinBuffer >= 0x80800000 ? mount.ReadTagData( mesh.SkinBuffer ) : null;
				var ibHeader = mount.ReadTag( mesh.IndexBuffer );
				var ib = mount.ReadTagData( mesh.IndexBuffer );
				bool wide = BufferHeader.Is32Bit( ibHeader );
				var read = GearModelLoader.ReadVertices( model, vb0, uvs );
				int vertexCount = read.Length;
				var remap = new int[vertexCount];

				foreach ( var part in mesh.Parts )
				{
					if ( !part.IsDrawn && !part.IsOverlay || hidden.Contains( part.Group ) ) continue;
					var hash = owned.Of( part );
					if ( EnemyCatalog.HardLight.Contains( hash ) ) continue;
					var all = GearModelLoader.Triangles( ib, wide, part );
					if ( arm is not null ) all = Keep( all, v => v < vertexCount && InView( skeleton, arm, Weights( vb0, skin, v, skeleton.Count ), read[v].Position ) );
					var face = mount.Face( hash );
					foreach ( var (paint, triangles) in face is not null ? ByHeight( all, i => i < vertexCount ? read[i].TexCoord.y : 0 ) : mount.ByPaint( hash, part.IsOverlay, all, i => i < vertexCount ? read[i].TexCoord : default ) )
					{
						if ( triangles.Count == 0 ) continue;
						if ( !materials.TryGetValue( (hash, paint), out var material ) )
							materials[(hash, paint)] = material = face is null ? mount.Material( hash, part.IsOverlay, paint ) : paint == 0 ? face.Plane : face.Eyes;
						if ( material is null ) continue;

						Array.Fill( remap, -1 );
						var vertices = new List<SkinnedVertex>();
						var positions = new List<Vector3>();
						var indices = new List<int>( triangles.Count );
						foreach ( var index in triangles )
						{
							if ( index >= vertexCount ) { indices.Clear(); break; }
							int local = remap[index];
							if ( local < 0 )
							{
								remap[index] = local = vertices.Count;
								var g = read[index];
								if ( part.Stage == 2 ) g.Position += g.Normal * (enemy.HasValue ? 0.12f : GearModelLoader.MarkingLift);
								var (bones, weights) = rigid ? (new Color32( 0, 0, 0, 0 ), new Color32( 255, 0, 0, 0 )) : Weights( vb0, skin, index, joints?.Length ?? skeleton?.Count ?? 1 );
								if ( joints is not null ) bones = new Color32( (byte)joints[bones.r], (byte)joints[bones.g], (byte)joints[bones.b], (byte)joints[bones.a] );
								vertices.Add( new SkinnedVertex( g.Position, g.Normal, g.Tangent, g.TexCoord, bones, weights ) );
								positions.Add( g.Position );
								Carry( bones.r, weights.r, g.Position );
								Carry( bones.g, weights.g, g.Position );
								Carry( bones.b, weights.b, g.Position );
								Carry( bones.a, weights.a, g.Position );
							}
							indices.Add( local );
						}
						if ( indices.Count == 0 ) continue;

						var m = new Mesh( material );
						m.CreateVertexBuffer( vertices.Count, vertices );
						m.CreateIndexBuffer( indices.Count, indices );
						m.Bounds = BBox.FromPoints( positions );
						builder.AddMesh( m );
					}
				}
			}
		}

		for ( int i = 0; skeleton is not null && i < skeleton.Count; i++ )
		{
			int p = skeleton.Parent[i];
			builder.AddBone( BoneName( skeleton, i ), skeleton.ModelPosition[i] * Scale, skeleton.ModelRotation[i], carried[i] ?? default,
				p >= 0 && p < i ? BoneName( skeleton, p ) : null );
		}
		if ( skeleton is not null ) _carried[modelHash] = carried;
		return MarathonMount.Holding( builder.Create() );
	}

	/// <summary>
	/// The body's bone for each bone of something worn: the one of the same name, or of the nearest parent that has one
	/// (a face has bones the body lacks). A piece without a skeleton hangs on the bone nearest its middle.
	/// </summary>
	static int[] Joints( MarathonMount mount, TigerSkeleton body, byte[] data, GearModel piece, uint rig )
	{
		var joints = new int[Math.Clamp( data.Length >= 0x9C ? BitConverter.ToInt32( data, 0x98 ) : 1, 1, 256 )];
		var middle = new Vector3( piece.BoundsMin.X + piece.BoundsMax.X, piece.BoundsMin.Y + piece.BoundsMax.Y, piece.BoundsMin.Z + piece.BoundsMax.Z ) / 2;
		int near = 0;
		for ( int b = 1; b < body.Count; b++ )
			if ( body.ModelPosition[b].Distance( middle ) < body.ModelPosition[near].Distance( middle ) ) near = b;
		var own = rig != 0 ? TigerSkeleton.Read( mount.ReadTag( rig ) ) : null;
		for ( int j = 0; j < joints.Length; j++ )
		{
			joints[j] = near;
			for ( int b = own is not null && j < own.Count ? j : -1; b >= 0; b = own.Parent[b] < b ? own.Parent[b] : -1 )
			{
				int at = Array.IndexOf( body.NameHash, own.NameHash[b] );
				// The root is every bone's last parent, and stays on the ground.
				if ( at <= 0 ) continue;
				joints[j] = at;
				break;
			}
		}
		return joints;
	}

	/// <summary>A face's plane (0) and its eyes (1), told apart by texture v.</summary>
	static IEnumerable<(int Paint, List<int> Triangles)> ByHeight( List<int> triangles, Func<int, float> v ) =>
		Enumerable.Range( 0, triangles.Count / 3 ).GroupBy( t => v( triangles[t * 3] ) + v( triangles[t * 3 + 1] ) + v( triangles[t * 3 + 2] ) > 3.001f ? 1 : 0 )
			.Select( g => (g.Key, g.SelectMany( t => triangles.GetRange( t * 3, 3 ) ).ToList()) );

	/// <summary>Everything from the upper arms out, on the runner rig.</summary>
	static bool[] ArmBones( TigerSkeleton s )
	{
		var arm = new bool[s.Count];
		for ( int i = 0; i < s.Count; i++ )
			arm[i] = i is ArmRig.LeftUpper or ArmRig.RightUpper || s.Parent[i] >= 0 && s.Parent[i] < i && arm[s.Parent[i]];
		return arm;
	}

	/// <summary>
	/// Whether a vertex belongs to the first-person arms: the forearm and hand, and the upper arm
	/// near the elbow. The shoulder end is left out: it would sit beside the camera as an open tube.
	/// </summary>
	static bool InView( TigerSkeleton s, bool[] arm, (Color32 Bones, Color32 Weights) w, Vector3 position )
	{
		int bone = w.Weights.g > w.Weights.r ? w.Bones.g : w.Bones.r;
		if ( !arm[bone] ) return false;
		for ( int b = bone; b >= 0; b = s.Parent[b] )
			if ( b is ArmRig.LeftFore or ArmRig.RightFore ) return true;
		int elbow = position.y > 0 == s.ModelPosition[ArmRig.LeftFore].y > 0 ? ArmRig.LeftFore : ArmRig.RightFore;
		return position.Distance( s.ModelPosition[elbow] * Scale ) < 6f;
	}

	static List<int> Keep( List<int> triangles, Func<int, bool> keep )
	{
		var result = new List<int>();
		for ( int i = 0; i + 2 < triangles.Count; i += 3 )
			if ( keep( triangles[i] ) && keep( triangles[i + 1] ) && keep( triangles[i + 2] ) )
				result.AddRange( triangles.GetRange( i, 3 ) );
		return result;
	}

	static (Color32 Bones, Color32 Weights) Weights( byte[] vb0, byte[] skin, int v, int boneCount )
	{
		short w = BitConverter.ToInt16( vb0, v * 24 + 6 );
		byte Clamp( int b ) => (byte)Math.Clamp( b, 0, boneCount - 1 );
		if ( w >= 0 && w < 2048 || skin is null )
			return (new Color32( Clamp( w ), 0, 0, 0 ), new Color32( 255, 0, 0, 0 ));

		if ( w >= 2048 )
		{
			int e = ((w - 2048) * 8 + v % 8) * 4;
			if ( e + 4 > skin.Length ) return (new Color32( 0, 0, 0, 0 ), new Color32( 255, 0, 0, 0 ));
			return (new Color32( Clamp( skin[e] ), Clamp( skin[e + 1] ), 0, 0 ), new Color32( skin[e + 2], skin[e + 3], 0, 0 ));
		}

		int f = ((-w - 2048) * 8 + (v % 4) * 2) * 4;
		if ( f + 8 > skin.Length ) return (new Color32( 0, 0, 0, 0 ), new Color32( 255, 0, 0, 0 ));
		return (new Color32( Clamp( skin[f] ), Clamp( skin[f + 1] ), Clamp( skin[f + 4] ), Clamp( skin[f + 5] ) ),
			new Color32( skin[f + 2], skin[f + 3], skin[f + 6], skin[f + 7] ));
	}
}

public struct SkinnedVertex( Vector3 position, Vector3 normal, Vector4 tangent, Vector2 texcoord, Color32 bones, Color32 weights )
{
	[VertexLayout.Position] public Vector3 Position = position;
	[VertexLayout.Normal] public Vector3 Normal = normal;
	[VertexLayout.Tangent] public Vector4 Tangent = tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord = texcoord;
	[VertexLayout.BlendIndices] public Color32 BlendIndices = bones;
	[VertexLayout.BlendWeight] public Color32 BlendWeights = weights;
}
