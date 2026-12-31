using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>Loads a model with its skeleton, in the pose its vertices were made in.</summary>
internal sealed class SkinnedModelLoader( string assetPath ) : ResourceLoader<WarframeMount>
{
	/// <summary>Vertices store bone indices in a byte.</summary>
	const int MaxBones = 256;

	[StructLayout( LayoutKind.Sequential, Pack = 1 )]
	struct Vertex
	{
		[VertexLayout.Position]
		public Vector3 Position;
		[VertexLayout.Normal]
		public Vector3 Normal;
		[VertexLayout.Tangent]
		public Vector4 Tangent;
		[VertexLayout.TexCoord]
		public Vector2 TexCoord;
		[VertexLayout.BlendIndices]
		public Color32 BlendIndices;
		[VertexLayout.BlendWeight]
		public Color32 BlendWeights;
	}

	/// <summary>
	/// Gives the animations to add to the model, by name. It is only called when the model loads, so that mounting does not
	/// have to read them. Tracks are matched to bones by name, and bones without one stay in the bind pose.
	/// </summary>
	public Func<WarframeMount, IEnumerable<(string Name, AnimationData Animation)>> Animations { get; init; }

	/// <summary>A model does not keep its materials alive. Without this they lose their textures when a scene loads.</summary>
	Material[] _materials;

	protected override object Load()
	{
		var data = SkinnedModelData.Read( Host.ModelHeaders.Read( assetPath ), Host.ModelBodies.Read( assetPath ), Host.ModelDetails.Read( assetPath ) );
		_materials = data.Parts.Select( ( _, i ) => ModelLoader.LoadMaterial( Host, assetPath, data.Materials.ElementAtOrDefault( i ) ) ).ToArray();
		var builder = Model.Builder.WithName( Path );
		var skeleton = new Skeleton( data );
		skeleton.AddTo( builder );

		var tracePoints = new List<Vector3>();
		var traceIndices = new List<int>();
		for ( int lod = 0; lod < SkinnedModelData.LodCount; lod++ )
		{
			// The coarsest levels are often the same geometry.
			if ( lod > 0 && data.Parts.All( x => x.LodStarts[lod] == x.LodStarts[lod - 1] && x.LodCounts[lod] == x.LodCounts[lod - 1] ) ) break;
			for ( int i = 0; i < data.Parts.Count; i++ )
			{
				var part = data.Parts[i];
				if ( part.LodCounts[lod] == 0 ) continue;
				var (vertices, indices) = ExtractPart( data, part, lod, skeleton.Slots );
				var mesh = new Mesh( _materials[i] ) { Bounds = BBox.FromPoints( vertices.Select( x => x.Position ) ) };
				mesh.CreateVertexBuffer( vertices.Count, vertices );
				mesh.CreateIndexBuffer( indices.Count, indices );
				builder.AddMesh( mesh, lod );
				if ( lod > 0 ) continue;
				traceIndices.AddRange( indices.Select( x => x + tracePoints.Count ) );
				tracePoints.AddRange( vertices.Select( x => x.Position ) );
			}
		}

		if ( traceIndices.Count > 0 ) builder.AddTraceMesh( tracePoints, traceIndices );
		ModelLoader.AddCollision( builder, data.Collision, tracePoints );
		if ( Animations is not null )
			foreach ( var (name, animation) in Animations( Host ) ) skeleton.AddAnimation( builder, name, animation );
		return builder.Create();
	}

	protected override void Shutdown()
	{
		_materials = null;
		base.Shutdown();
	}

	/// <summary>Copies the vertices a part uses. The winding is reversed because the handedness changes.</summary>
	static (List<Vertex> Vertices, List<int> Indices) ExtractPart( SkinnedModelData data, SkinnedModelData.Part part, int lod, int[] slots )
	{
		var scale = data.Scale * (ModelLoader.InchesPerMeter / short.MaxValue);
		var source = data.Indices.AsSpan( part.LodStarts[lod], part.LodCounts[lod] );
		var vertices = new List<Vertex>();
		var indices = new List<int>( source.Length );
		var remap = new Dictionary<int, int>();
		for ( int i = 0; i + 3 <= source.Length; i += 3 )
		{
			for ( int corner = 2; corner >= 0; corner-- )
			{
				int index = source[i + corner];
				if ( !remap.TryGetValue( index, out int target ) )
				{
					remap[index] = target = vertices.Count;
					vertices.Add( ReadVertex( data.Vertices.AsSpan( index * SkinnedModelData.VertexSize, SkinnedModelData.VertexSize ), scale, part.Bones, slots ) );
				}
				indices.Add( target );
			}
		}
		return (vertices, indices);
	}

	static Vertex ReadVertex( ReadOnlySpan<byte> src, Vector3 scale, int[] partBones, int[] slots )
	{
		var position = new Vector3( BinaryPrimitives.ReadInt16LittleEndian( src ), BinaryPrimitives.ReadInt16LittleEndian( src[2..] ), BinaryPrimitives.ReadInt16LittleEndian( src[4..] ) );
		// Changing handedness flips the bitangent.
		float bitangentSign = BinaryPrimitives.ReadInt16LittleEndian( src[6..] ) < 0 ? 1 : -1;

		// The first three weights have 10 bits each, and the last is what remains.
		uint bits = BinaryPrimitives.ReadUInt32LittleEndian( src[28..] );
		int first = (int)(bits & 1023), second = (int)(bits >> 10 & 1023), third = (int)(bits >> 20 & 1023);
		int fourth = Math.Max( 1023 - first - second - third, 0 );
		byte b = ToByte( second ), c = ToByte( third ), d = ToByte( fourth );
		return new Vertex
		{
			Position = ModelLoader.ToWorld( position * scale ),
			Normal = ModelLoader.ToWorld( ModelLoader.ReadDirection( src[8..] ) ),
			Tangent = new Vector4( ModelLoader.ToWorld( ModelLoader.ReadDirection( src[12..] ) ), bitangentSign ),
			TexCoord = new Vector2( (float)BinaryPrimitives.ReadHalfLittleEndian( src[16..] ), (float)BinaryPrimitives.ReadHalfLittleEndian( src[18..] ) ),
			BlendIndices = new Color32( Slot( src[24], first ), Slot( src[25], second ), Slot( src[26], third ), Slot( src[27], fourth ) ),
			// The largest weight takes the rounding error, so that they add up to one.
			BlendWeights = new Color32( (byte)Math.Max( 255 - b - c - d, 0 ), b, c, d )
		};

		static byte ToByte( int weight ) => (byte)((weight * 255 + 511) / 1023);
		// Unused indices can be out of range.
		byte Slot( byte index, int weight ) => weight > 0 ? (byte)slots[partBones[index]] : (byte)0;
	}

	/// <summary>The bones that the model gets. That is all of them, unless there are more than a vertex can refer to.</summary>
	sealed class Skeleton
	{
		readonly SkinnedModelData _data;
		readonly List<int> _kept;
		readonly string[] _names;

		/// <summary>The bone in the model that each bone of the data ends up as. Removed bones follow their closest ancestor.</summary>
		public int[] Slots { get; }

		public Skeleton( SkinnedModelData data )
		{
			_data = data;
			var bones = data.Bones;
			var skinned = data.Parts.SelectMany( x => x.Bones ).ToHashSet();
			// Children come after their parents, so the removed ones are mostly at the ends of chains.
			_kept = Enumerable.Range( 0, bones.Count ).OrderByDescending( x => x == 0 || skinned.Contains( x ) ).Take( MaxBones ).Order().ToList();
			Slots = new int[bones.Count];
			for ( int i = 0; i < bones.Count; i++ )
			{
				int slot = _kept.BinarySearch( i );
				Slots[i] = slot >= 0 ? slot : Slots[bones[i].Parent];
			}

			var used = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			_names = new string[_kept.Count];
			for ( int slot = 0; slot < _names.Length; slot++ )
			{
				var name = string.IsNullOrEmpty( bones[_kept[slot]].Name ) ? "bone" : bones[_kept[slot]].Name;
				_names[slot] = used.Add( name ) ? name : $"{name}_{_kept[slot]}";
				used.Add( _names[slot] );
			}
		}

		int ParentSlot( int slot ) => _data.Bones[_kept[slot]].Parent is >= 0 and var parent ? Slots[parent] : -1;

		public void AddTo( ModelBuilder builder )
		{
			var pose = ToModelSpace( _data.Bones.Select( x => ToTransform( x.Position, x.Rotation ) ).ToArray() );
			for ( int slot = 0; slot < _kept.Count; slot++ )
			{
				// Models with meshes have their bones in model space.
				var bind = pose[_kept[slot]];
				int parent = ParentSlot( slot );
				builder.AddBone( _names[slot], bind.Position, bind.Rotation, parent < 0 ? null : _names[parent] );
			}
		}

		public void AddAnimation( ModelBuilder builder, string name, AnimationData animation )
		{
			var bones = _data.Bones;
			var tracks = bones.Select( x => Array.IndexOf( animation.TrackNames, x.Name ) ).ToArray();
			var output = builder.AddAnimation( name, AnimationData.FrameRate );
			var local = new Transform[bones.Count];
			var frame = new Transform[_kept.Count];
			for ( int i = 0; i < animation.FrameCount; i++ )
			{
				for ( int bone = 0; bone < bones.Count; bone++ )
				{
					var (position, rotation) = (bones[bone].Position, bones[bone].Rotation);
					if ( tracks[bone] >= 0 && animation.Affects( tracks[bone] ) )
					{
						animation.Sample( tracks[bone], i, out position, out rotation, out _ );
						if ( bones[bone].Parent >= 0 ) position *= bones[bones[bone].Parent].Scale;
					}
					local[bone] = ToTransform( position, rotation );
				}

				// Frames are relative to the parent, which is another one where bones were removed.
				var pose = _kept.Count < bones.Count ? ToModelSpace( local ) : null;
				for ( int slot = 0; slot < frame.Length; slot++ )
				{
					int parent = ParentSlot( slot );
					frame[slot] = pose is null || parent < 0 ? local[_kept[slot]] : pose[_kept[parent]].ToLocal( pose[_kept[slot]] );
				}
				output.AddFrame( frame.AsSpan() );
			}
		}

		Transform[] ToModelSpace( Transform[] local )
		{
			var result = new Transform[local.Length];
			for ( int i = 0; i < local.Length; i++ )
			{
				int parent = _data.Bones[i].Parent;
				result[i] = parent < 0 ? local[i] : result[parent].ToWorld( local[i] );
			}
			return result;
		}

		/// <summary>Changing handedness reverses the direction that rotations turn in.</summary>
		static Transform ToTransform( Vector3 position, Vector4 rotation )
			=> new( ModelLoader.ToWorld( position ) * ModelLoader.InchesPerMeter, new Rotation( -rotation.z, rotation.x, -rotation.y, rotation.w ) );
	}
}
