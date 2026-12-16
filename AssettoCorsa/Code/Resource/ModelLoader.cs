using System;
using System.Runtime.InteropServices;

namespace AssettoCorsa;

[StructLayout( LayoutKind.Sequential, Pack = 1 )]
struct StaticVertex( Vector3 position, Vector3 normal, Vector4 tangent, Vector2 texcoord )
{
	[VertexLayout.Position] public Vector3 Position = position;
	[VertexLayout.Normal] public Vector3 Normal = normal;
	[VertexLayout.Tangent] public Vector4 Tangent = tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord = texcoord;
}

[StructLayout( LayoutKind.Sequential, Pack = 1 )]
struct SkinnedVertex( Vector3 position, Vector3 normal, Vector4 tangent, Vector2 texcoord, Color32 blendIndices, Color32 blendWeights )
{
	[VertexLayout.Position] public Vector3 Position = position;
	[VertexLayout.Normal] public Vector3 Normal = normal;
	[VertexLayout.Tangent] public Vector4 Tangent = tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord = texcoord;
	[VertexLayout.BlendIndices] public Color32 BlendIndices = blendIndices;
	[VertexLayout.BlendWeight] public Color32 BlendWeights = blendWeights;
}

/// <summary>
/// Converts one KN5 file into a s&amp;box model: every kept mesh node becomes a
/// <see cref="Mesh"/> in baked world space (node matrices applied in AC space first),
/// skinned meshes keep their bones in bind pose. Materials are lazy children resolved
/// by <see cref="ResolveChild"/> as <c>materials/{index}.vmat</c>. Coordinates are
/// converted by <see cref="ToSandboxPosition"/> (AC metres, Y-up, right-handed as
/// stored → s&amp;box inches, X forward / Y left / Z up at 39.37 units per metre).
/// Vertex decode reads each mesh's block once and converts/validates in a single
/// scalar pass (no per-vertex allocations); meshes whose stored data is garbage
/// (out-of-range indices, non-finite vertices — e.g. CSP vertex-masked mods whose
/// header stayed plain) are dropped instead of handing the GPU data that can hang it.
/// </summary>
public sealed class ModelLoader( string kn5Rel, string partMode = null ) : ResourceLoader<GameMount>, IThumbnailProvider
{
	const float Meter = 39.37f;

	// AC (x right, y up, z back) -> sandbox (x = -z back, y = -x right, z = y up)
	static Vector3 ToSandbox( Vector3 v ) => new( -v.z, -v.x, v.y );
	static Vector3 ToSandboxPosition( Vector3 v ) => ToSandbox( v ) * Meter;

	sealed class PreparedMesh
	{
		public NodeClass Class;
		public int MaterialId;
		public ushort[] Indices;
		/// <summary>Vertex positions after world bake (AC space, metres), before skinning/conversion.</summary>
		public Vector3[] WorldPositions;
		/// <summary>Raw mesh-local positions, for the weighted bone-matrix bake fallback.</summary>
		public Vector3[] LocalPositions;
		public Vector3[] Normals;
		public Vector3[] Tangents;
		public Vector2[] Uvs;
		public Vector4[] Weights;
		public Vector4[] BoneIndexValues;
		public List<(Name Name, float[][] Matrix)> Bones = new();
		/// <summary>False when any weight/bone index is non-finite or out of range; the mesh
		/// then takes the static bake path instead of GPU skinning.</summary>
		public bool BonesValid = true;
		/// <summary>False when stored data is garbage (non-finite/absurd vertices or
		/// out-of-range indices); the mesh is dropped entirely.</summary>
		public bool IsValid = true;
		/// <summary>False for meshes AC does not draw (visible=false, non-renderable, or an
		/// invisible/shadow-only shader): excluded from rendering but kept in the trace mesh
		/// (collision geometry lives there, e.g. tracks' physical.kn5).</summary>
		public bool Render = true;
		/// <summary>True for AC collision geometry (physical/invisible marked by mesh or
		/// material name, or invisible shader), as opposed to merely non-renderable meshes
		/// (camera-facing foliage billboards are renderable in AC despite ren=false).</summary>
		public bool Physical;
		/// <summary>Wheel corner this mesh belongs to (LF/RF/LR/RR), or null for bodywork.</summary>
		public string WheelCorner;
		/// <summary>Wheel hub world position (AC space), for wheel-mode recentering.</summary>
		public Vector3 HubPos;
		/// <summary>AC-physical mesh (TrackAvatar::processPhysicsNode): a plain mesh whose name
		/// starts with a number other than 0 (sector id), whatever its flags say, or the first
		/// mesh child of an <c>AC_POBJECT*</c> node (a loose collision object).</summary>
		public bool AcPhysical;
	}

	static string LodGroupKey( string name )
	{
		if ( name.Length >= 6
			&& name.AsSpan( name.Length - 6, 5 ).Equals( "_LOD_", StringComparison.OrdinalIgnoreCase )
			&& char.IsAsciiLetterOrDigit( name[^1] ) )
			return name[..^6];
		return name;
	}

	/// <summary>Node indices to emit: per LOD group, the minimum <c>LodIn</c>, preferring <c>_LOD_A</c>/<c>_LOD_0</c>.</summary>
	static HashSet<int> KeepLodNodes( Kn5 kn5 )
	{
		var groups = new Dictionary<string, List<int>>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < kn5.Nodes.Count; i++ )
		{
			var node = kn5.Nodes[i];
			if ( node.Mesh is null ) continue;
			var key = LodGroupKey( node.Name.Text );
			if ( !groups.TryGetValue( key, out var list ) ) groups[key] = list = new List<int>();
			list.Add( i );
		}

		var keep = new HashSet<int>();
		foreach ( var list in groups.Values )
		{
			var minLod = list.Min( i => kn5.Nodes[i].Mesh.LodIn );
			var best = list.FirstOrDefault( i => kn5.Nodes[i].Mesh.LodIn == minLod
				&& (kn5.Nodes[i].Name.Text.EndsWith( "_LOD_A", StringComparison.OrdinalIgnoreCase )
					|| kn5.Nodes[i].Name.Text.EndsWith( "_LOD_0", StringComparison.OrdinalIgnoreCase )) );
			if ( best == 0 ) best = list.First( i => kn5.Nodes[i].Mesh.LodIn == minLod );
			keep.Add( best );
		}
		return keep;
	}

	/// <summary>`NKUtils::getSectorID`: the number a name starts with (`std::stoi`, exceptions
	/// swallowed → 0 when there is none or it does not fit).</summary>
	static int SectorId( string name )
	{
		var i = 0;
		while ( i < name.Length && (name[i] == ' ' || name[i] == '\t') ) i++;
		var negative = false;
		if ( i < name.Length && (name[i] == '+' || name[i] == '-') )
		{
			negative = name[i] == '-';
			i++;
		}
		long value = 0;
		var any = false;
		while ( i < name.Length && name[i] >= '0' && name[i] <= '9' )
		{
			any = true;
			value = value * 10 + (name[i] - '0');
			if ( value > int.MaxValue ) return 0;
			i++;
		}
		return any ? (negative ? -(int)value : (int)value) : 0;
	}

	static bool IsPobjectFirstChild( Kn5 kn5, int nodeIndex )
	{
		var parentIndex = kn5.Nodes[nodeIndex].Parent;
		if ( parentIndex < 0 ) return false;
		var parent = kn5.Nodes[parentIndex];
		return parent.Name.Text.StartsWith( "AC_POBJECT", StringComparison.Ordinal )
			&& parent.Children.Count > 0 && parent.Children[0] == nodeIndex;
	}

	/// <summary>Wheel corner (LF/RF/LR/RR) of the highest ancestor (including self) named
	/// like a wheel group (<c>WHEEL_LF</c>, <c>TYRE_LF</c>, ...), else null. Hub position is
	/// that node's world translation.</summary>
	internal static string WheelCornerOf( Kn5 kn5, int nodeIndex, out Vector3 hubPos )
	{
		hubPos = default;
		string best = null;
		for ( var at = nodeIndex; at >= 0; at = kn5.Nodes[at].Parent )
		{
			var upper = kn5.Nodes[at].Name.Text.ToUpperInvariant();
			if ( !upper.Contains( "WHEEL" ) && !upper.Contains( "TYRE" ) && !upper.Contains( "TIRE" ) ) continue;
			var corner = CornerToken( upper );
			if ( corner is null ) continue;
			best = corner;
			var w = Kn5IO.WorldMatrix( kn5, at );
			hubPos = new Vector3( w[3][0], w[3][1], w[3][2] );
		}
		return best;
	}

	static string CornerToken( string upper )
	{
		foreach ( var (token, corner) in new[] { ("LF", "LF"), ("RF", "RF"), ("LR", "LR"), ("RR", "RR"), ("FL", "LF"), ("FR", "RF"), ("RL", "LR") } )
		{
			var i = 0;
			while ( true )
			{
				var at = upper.IndexOf( token, i, StringComparison.Ordinal );
				if ( at < 0 ) break;
				var beforeOk = at == 0 || !char.IsLetterOrDigit( upper[at - 1] );
				var afterAt = at + token.Length;
				var afterOk = afterAt >= upper.Length || !char.IsLetterOrDigit( upper[afterAt] );
				if ( beforeOk && afterOk ) return corner;
				i = at + 1;
			}
		}
		return null;
	}

	PreparedMesh Prepare( Kn5 kn5, Kn5Reader reader, int nodeIndex )
	{
		var node = kn5.Nodes[nodeIndex];
		var meshInfo = node.Mesh;
		var world = Kn5IO.WorldMatrix( kn5, nodeIndex );
		var count = (int)meshInfo.VertexCount;
		var stride = (int)meshInfo.VertexStride;
		var skinned = node.Class == NodeClass.SkinnedMesh;
		var block = reader.RawBlock( meshInfo.VertexOffset, checked(count * stride) );

		float F( int at ) => BitConverter.ToSingle( block, at );

		// world matrix elements (row-vector: out[j] = sum_i p[i] * M[i][j], translation row 3)
		var m00 = world[0][0]; var m01 = world[0][1]; var m02 = world[0][2];
		var m10 = world[1][0]; var m11 = world[1][1]; var m12 = world[1][2];
		var m20 = world[2][0]; var m21 = world[2][1]; var m22 = world[2][2];
		var m30 = world[3][0]; var m31 = world[3][1]; var m32 = world[3][2];

		var prepared = new PreparedMesh
		{
			Class = node.Class,
			MaterialId = (int)meshInfo.MaterialId,
			Indices = reader.Indices( meshInfo ),
			Bones = meshInfo.Bones,
			WorldPositions = new Vector3[count],
			LocalPositions = new Vector3[count],
			Normals = new Vector3[count],
			Tangents = new Vector3[count],
			Uvs = new Vector2[count],
			Weights = new Vector4[count],
			BoneIndexValues = new Vector4[count],
		};

		var badVert = new bool[count];
		// One fused pass: parse, validate (finite, sane magnitude, bone ranges), bake world space.
		for ( int i = 0; i < count; i++ )
		{
			var o = i * stride;
			var px = F( o ); var py = F( o + 4 ); var pz = F( o + 8 );
			var nx = F( o + 12 ); var ny = F( o + 16 ); var nz = F( o + 20 );
			var u = F( o + 24 ); var v = F( o + 28 );
			var tx = F( o + 32 ); var ty = F( o + 36 ); var tz = F( o + 40 );

			if ( !float.IsFinite( px ) || !float.IsFinite( py ) || !float.IsFinite( pz )
				|| MathF.Abs( px ) > 100000f || MathF.Abs( py ) > 100000f || MathF.Abs( pz ) > 100000f )
			{
				// Garbage vertex (exporter artifact, e.g. positions at 1e30): mark it and
				// filter its triangles below instead of dropping the whole mesh.
				badVert[i] = true;
				px = py = pz = 0f;
			}
			if ( !float.IsFinite( nx ) || !float.IsFinite( ny ) || !float.IsFinite( nz ) ) { nx = 0f; ny = 1f; nz = 0f; }
			if ( !float.IsFinite( u ) || !float.IsFinite( v ) ) { u = 0f; v = 0f; }
			if ( !float.IsFinite( tx ) || !float.IsFinite( ty ) || !float.IsFinite( tz ) ) { tx = 1f; ty = 0f; tz = 0f; }

			if ( skinned )
			{
				var w0 = F( o + 44 ); var w1 = F( o + 48 ); var w2 = F( o + 52 ); var w3 = F( o + 56 );
				var b0 = F( o + 60 ); var b1 = F( o + 64 ); var b2 = F( o + 68 ); var b3 = F( o + 72 );
				prepared.Weights[i] = new Vector4( w0, w1, w2, w3 );
				prepared.BoneIndexValues[i] = new Vector4( b0, b1, b2, b3 );
				if ( prepared.BonesValid )
				{
					foreach ( var (w, b) in new[] { (w0, b0), (w1, b1), (w2, b2), (w3, b3) } )
					{
						var bone = MathF.Round( b );
						if ( !float.IsFinite( w ) || !float.IsFinite( bone ) || bone < 0 || bone >= meshInfo.Bones.Count )
						{
							prepared.BonesValid = false;
							break;
						}
					}
				}
			}

			prepared.LocalPositions[i] = new Vector3( px, py, pz );
			prepared.WorldPositions[i] = new Vector3(
				px * m00 + py * m10 + pz * m20 + m30,
				px * m01 + py * m11 + pz * m21 + m31,
				px * m02 + py * m12 + pz * m22 + m32 );
			prepared.Normals[i] = new Vector3(
				nx * m00 + ny * m10 + nz * m20,
				nx * m01 + ny * m11 + nz * m21,
				nx * m02 + ny * m12 + nz * m22 );
			prepared.Tangents[i] = new Vector3(
				tx * m00 + ty * m10 + tz * m20,
				tx * m01 + ty * m11 + tz * m21,
				tx * m02 + ty * m12 + tz * m22 );
			prepared.Uvs[i] = new Vector2( u, v );
		}

		{
			foreach ( var idx in prepared.Indices )
			{
				if ( idx >= count )
				{
					prepared.IsValid = false;
					break;
				}
			}
		}

		var matData = meshInfo.MaterialId < (uint)kn5.Materials.Count
			? kn5.Materials[(int)meshInfo.MaterialId]
			: null;
		var shaderName = matData?.Shader.Text ?? "";
		var matName = matData?.Name.Text ?? "";
		var nodeName = node.Name.Text;
		var isHelperMesh = nodeName.Contains( "dummy", StringComparison.OrdinalIgnoreCase )
			|| nodeName.Contains( "placeholder", StringComparison.OrdinalIgnoreCase )
			|| nodeName.Contains( "collider", StringComparison.OrdinalIgnoreCase )
			|| nodeName.Contains( "collision", StringComparison.OrdinalIgnoreCase )
			|| nodeName.StartsWith( "AC_PIT_", StringComparison.OrdinalIgnoreCase )
			|| nodeName.StartsWith( "AC_HOTLAP_START_", StringComparison.OrdinalIgnoreCase )
			|| nodeName.StartsWith( "AC_START_", StringComparison.OrdinalIgnoreCase )
			|| nodeName.StartsWith( "AC_GRID_", StringComparison.OrdinalIgnoreCase )
			|| nodeName.StartsWith( "AC_TIME_", StringComparison.OrdinalIgnoreCase );
		// AC collision geometry is authored separately and marked by name (physical_* /
		// INVISIBLEWALL materials, *_physical meshes, invisible shaders), typically with
		// renderable=false. Camera-facing billboards are also renderable=false but are
		// drawn in AC, so ren=false alone does not make a mesh physical or invisible.
		var physicalMarked = matName.Contains( "physical", StringComparison.OrdinalIgnoreCase )
			|| nodeName.Contains( "physical", StringComparison.OrdinalIgnoreCase );
		var invisibleMarked = shaderName.Contains( "invisible", StringComparison.OrdinalIgnoreCase )
			|| matName.Contains( "invisible", StringComparison.OrdinalIgnoreCase );
		prepared.Physical = physicalMarked || invisibleMarked;
		prepared.AcPhysical = node.Class == NodeClass.Mesh && (SectorId( nodeName ) != 0 || IsPobjectFirstChild( kn5, nodeIndex ));
		var fileStem = kn5Rel[(kn5Rel.LastIndexOf( '/' ) + 1)..];
		var dotAt = fileStem.LastIndexOf( '.' );
		if ( dotAt > 0 ) fileStem = fileStem[..dotAt];
		var physicalFile = fileStem.Contains( "physical", StringComparison.OrdinalIgnoreCase )
			|| fileStem.Contains( "collider", StringComparison.OrdinalIgnoreCase );
		var isCamerafacing = nodeName.Contains( "camerafacing", StringComparison.OrdinalIgnoreCase );
		prepared.Render = meshInfo.IsVisible
			&& !physicalFile
			&& !invisibleMarked
			&& !isHelperMesh
			&& !(node.Class == NodeClass.Mesh && !meshInfo.IsRenderable && !isCamerafacing);
		// Inactive ancestor hides the subtree (rustyAC drawn() walks parents).
		for ( var at = kn5.Nodes[nodeIndex].Parent; at >= 0; at = kn5.Nodes[at].Parent )
		{
			if ( !kn5.Nodes[at].Active ) { prepared.Render = false; break; }
		}
		if ( prepared.IsValid )
		{
			// Drop triangles referencing garbage/out-of-range vertices; keep the rest.
			var filtered = new List<ushort>( prepared.Indices.Length );
			for ( int t = 0; t + 2 < prepared.Indices.Length; t += 3 )
			{
				var ia = prepared.Indices[t]; var ib = prepared.Indices[t + 1]; var ic = prepared.Indices[t + 2];
				if ( ia >= count || ib >= count || ic >= count ) continue;
				if ( badVert[ia] || badVert[ib] || badVert[ic] ) continue;
				filtered.Add( ia ); filtered.Add( ib ); filtered.Add( ic );
			}
			prepared.Indices = filtered.ToArray();
			if ( filtered.Count < 3 ) prepared.IsValid = false;
		}

		return prepared;
	}

	/// <summary>Weighted bone-matrix bake in mesh-local AC space (skinned fallback).</summary>
	static Vector3[] BakeSkinned( PreparedMesh mesh )
	{
		var output = new Vector3[mesh.LocalPositions.Length];
		for ( int i = 0; i < output.Length; i++ )
		{
			var p = mesh.LocalPositions[i];
			var w4 = mesh.Weights[i];
			var b4 = mesh.BoneIndexValues[i];
			var weights = new[] { w4.x, w4.y, w4.z, w4.w };
			var bones = new[] { b4.x, b4.y, b4.z, b4.w };
			var sum = Vector3.Zero;
			for ( int k = 0; k < 4; k++ )
			{
				var w = MathF.Max( weights[k], 0f );
				if ( w <= 0f ) continue;
				var bone = (int)MathF.Round( bones[k] );
				if ( bone < 0 || bone >= mesh.Bones.Count ) continue;
				var m = mesh.Bones[bone].Matrix;
				sum += new Vector3(
					p.x * m[0][0] + p.y * m[1][0] + p.z * m[2][0] + m[3][0],
					p.x * m[0][1] + p.y * m[1][1] + p.z * m[2][1] + m[3][1],
					p.x * m[0][2] + p.y * m[1][2] + p.z * m[2][2] + m[3][2] ) * w;
			}
			output[i] = sum;
		}
		return output;
	}

	Kn5 Kn5() => GameMount.OpenKn5( Host.FileSystem, kn5Rel );

	Texture thumbnail;
	bool thumbnailTried;

	/// <summary>AC's own showroom preview (<c>ui/preview.jpg</c> etc. of the car/track folder)
	/// when one exists: asset browsers that consult <see cref="IThumbnailProvider"/> use it
	/// instead of rendering the model (which would decode every mesh and texture).</summary>
	public Texture Thumbnail
	{
		get
		{
			if ( thumbnailTried ) return thumbnail;
			thumbnailTried = true;

			var parts = kn5Rel.Split( '/' );
			if ( parts.Length < 3 ) return null;
			var root = $"{parts[0]}/{parts[1]}/{parts[2]}";

			foreach ( var candidate in new[] { "preview.jpg", "preview_default.jpg", "preview.png", "preview2.jpg" } )
			{
				var rel = $"{root}/ui/{candidate}";
				if ( !Host.FileSystem.FileExists( rel ) ) continue;
				var data = Host.FileSystem.ReadAllBytes( rel ).ToArray();
				return thumbnail = TextureDecode.FromImageBytes( data, rel );
			}
			return null;
		}
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = default;
		const string prefix = "materials/";
		const string suffix = ".vmat";
		if ( name.Length < prefix.Length + 1 + suffix.Length ) return null;
		if ( !name.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ) return null;
		if ( !name.EndsWith( suffix, StringComparison.OrdinalIgnoreCase ) ) return null;
		if ( !int.TryParse( name.AsSpan( prefix.Length, name.Length - prefix.Length - suffix.Length ), out var index ) ) return null;
		if ( index < 0 || index >= Kn5().Materials.Count ) return null;
		type = ResourceType.Material;
		return new MaterialLoader( kn5Rel, index );
	}

	protected override object Load()
	{
		var kn5 = Kn5();
		using var stream = Host.FileSystem.OpenRead( kn5Rel );
		var reader = new Kn5Reader( stream );
		var keep = KeepLodNodes( kn5 );

		var prepared = new List<PreparedMesh>();
		var globalBoneIndex = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		var globalBoneNames = new List<string>();
		var globalBoneMatrices = new List<float[][]>();
		var localToGlobal = new List<int[]>(); // parallel to prepared

		for ( int i = 0; i < kn5.Nodes.Count; i++ )
		{
			var node = kn5.Nodes[i];
			var meshInfo = node.Mesh;
			if ( meshInfo is null || !keep.Contains( i ) || !node.Active ) continue;
			if ( meshInfo.VertexCount == 0 || meshInfo.IndexCount < 3 ) continue;
			if ( meshInfo.MaterialId >= (uint)kn5.Materials.Count ) continue;

			var wheelCorner = WheelCornerOf( kn5, i, out var hubPos );
			if ( partMode == "body" && wheelCorner is not null ) continue;
			if ( partMode is not null && partMode.StartsWith( "wheel:" ) && wheelCorner != partMode[6..] ) continue;

			var p = Prepare( kn5, reader, i );
			if ( !p.IsValid ) continue;
			p.WheelCorner = wheelCorner;
			p.HubPos = hubPos;

			var map = new int[p.Bones.Count];
			for ( int b = 0; b < p.Bones.Count; b++ )
			{
				var boneName = p.Bones[b].Name.Text;
				if ( !globalBoneIndex.TryGetValue( boneName, out var g ) )
				{
					g = globalBoneNames.Count;
					globalBoneIndex[boneName] = g;
					globalBoneNames.Add( boneName );
					globalBoneMatrices.Add( p.Bones[b].Matrix );
				}
				map[b] = g;
			}

			prepared.Add( p );
			localToGlobal.Add( map );
		}

		if ( prepared.Count == 0 ) return null;

		// Per-mesh final positions in sandbox space, and whether skinning is usable.
		var useSkinning = new bool[prepared.Count];
		var finalPositions = new Vector3[prepared.Count][];
		for ( int i = 0; i < prepared.Count; i++ )
		{
			var p = prepared[i];
			useSkinning[i] = p.Class == NodeClass.SkinnedMesh && p.BonesValid
				&& p.Bones.Count >= 1 && p.Bones.Count <= 255
				&& (localToGlobal[i].Length == 0 || localToGlobal[i].Max() <= 255)
				&& globalBoneNames.Count <= 256;
			var basePositions = useSkinning[i]
				? p.WorldPositions
				: p.Class == NodeClass.SkinnedMesh ? BakeSkinned( p ) : p.WorldPositions;
			var isWheelMode = partMode is not null && partMode.StartsWith( "wheel:" );
			finalPositions[i] = (isWheelMode
				? basePositions.Select( pos => ToSandboxPosition( pos - p.HubPos ) )
				: basePositions.Select( pos => ToSandboxPosition( pos ) )).ToArray();
		}

		var bounds = BBox.FromPoints( finalPositions.SelectMany( ps => ps ) );
		var builder = Model.Builder.WithName( Path );

		if ( useSkinning.Any( u => u ) )
		{
			for ( int g = 0; g < globalBoneNames.Count; g++ )
			{
				var m = globalBoneMatrices[g];
				var translation = ToSandboxPosition( new Vector3( m[3][0], m[3][1], m[3][2] ) );
				builder.AddBone( globalBoneNames[g], translation, Rotation.Identity, bounds );
			}
		}

		var anyRender = prepared.Any( p => p.Render );
		// AC-way collision: when the model carries authored physical geometry, only
		// that collides; otherwise fall back to the rendered (non-alpha-tested) meshes.
		var anyPhysical = prepared.Any( p => p.AcPhysical );
		var tracePositions = new List<Vector3>();
		var traceIndices = new List<int>();
		var collisionPositions = new List<Vector3>();
		var collisionIndices = new List<int>();

		for ( int i = 0; i < prepared.Count; i++ )
		{
			var p = prepared[i];
			// Trace (collision) includes non-rendered meshes: AC collision geometry lives there.
			var baseIndex = tracePositions.Count;
			tracePositions.AddRange( finalPositions[i] );
			foreach ( var idx in p.Indices ) traceIndices.Add( baseIndex + idx );

			// Collision excludes alpha-tested meshes (grass cards, foliage): AC authors
			// collision separately (physical geometry, kept above), and decorative cards
			// must not be solid. They remain in the trace mesh for raycasts.
			if ( anyPhysical ? p.AcPhysical : !kn5.Materials[p.MaterialId].AlphaTested )
			{
				var collisionBase = collisionPositions.Count;
				collisionPositions.AddRange( finalPositions[i] );
				foreach ( var idx in p.Indices ) collisionIndices.Add( collisionBase + idx );
			}

			if ( !p.Render && anyRender ) continue;
			var material = p.MaterialId >= 0 && p.MaterialId < kn5.Materials.Count
				? Material.Load( $"{Path}/materials/{p.MaterialId}.vmat" )
				: null;
			if ( material is not { IsError: false } ) material = Host.FallbackMaterial ?? Material.Create( $"{Path}_fallback", GameMount.ShaderPath );
			if ( !p.Render ) material = Host.InvisibleMaterial ?? material;

			Vector3 NormalAt( int vi )
			{
				var n = ToSandbox( p.Normals[vi] );
				var len = n.Length;
				return len > 1e-8f ? n / len : Vector3.Up;
			}
			Vector4 TangentAt( int vi )
			{
				var t = ToSandbox( p.Tangents[vi] );
				var len = t.Length;
				var n = len > 1e-8f ? t / len : new Vector3( 1, 0, 0 );
				return new Vector4( n.x, n.y, n.z, 1f );
			}
			static float Component( Vector4 v, int k ) => k == 0 ? v.x : k == 1 ? v.y : k == 2 ? v.z : v.w;

			Mesh mesh;
			if ( useSkinning[i] )
			{
				var verts = new SkinnedVertex[p.WorldPositions.Length];
				for ( int vi = 0; vi < verts.Length; vi++ )
				{
					var indices = new byte[4];
					var weights = new byte[4];
					for ( int k = 0; k < 4; k++ )
					{
						var local = (int)MathF.Round( Component( p.BoneIndexValues[vi], k ) );
						indices[k] = local >= 0 && local < localToGlobal[i].Length
							? (byte)Math.Clamp( localToGlobal[i][local], 0, 255 )
							: (byte)0;
						weights[k] = (byte)MathF.Round( Math.Clamp( Component( p.Weights[vi], k ), 0f, 1f ) * 255f );
					}
					verts[vi] = new SkinnedVertex(
						finalPositions[i][vi], NormalAt( vi ), TangentAt( vi ), p.Uvs[vi],
						new Color32( indices[0], indices[1], indices[2], indices[3] ),
						new Color32( weights[0], weights[1], weights[2], weights[3] ) );
				}
				mesh = new Mesh( material ) { Bounds = BBox.FromPoints( finalPositions[i] ) };
				mesh.CreateVertexBuffer<SkinnedVertex>( verts.Length, verts );
			}
			else
			{
				var verts = new StaticVertex[p.WorldPositions.Length];
				for ( int vi = 0; vi < verts.Length; vi++ )
					verts[vi] = new StaticVertex( finalPositions[i][vi], NormalAt( vi ), TangentAt( vi ), p.Uvs[vi] );
				mesh = new Mesh( material ) { Bounds = BBox.FromPoints( finalPositions[i] ) };
				mesh.CreateVertexBuffer<StaticVertex>( verts.Length, verts );
			}
			mesh.CreateIndexBuffer( p.Indices.Length, p.Indices.Select( idx => (int)idx ).ToList() );
			builder.AddMesh( mesh );


		}
		if ( traceIndices.Count >= 3 )
			builder.AddTraceMesh( tracePositions.ToArray(), traceIndices.ToArray() );
		if ( collisionIndices.Count >= 3 && kn5Rel.StartsWith( "content/tracks/" ) )
			builder.AddCollisionMesh( collisionPositions.ToArray(), collisionIndices.ToArray() );
		return builder.Create();
	}
}
