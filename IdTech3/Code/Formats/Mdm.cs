namespace IdTech3.Formats;

/// <summary>Enemy Territory stores weighted surfaces in MDM and the shared player skeleton in MDX.</summary>
internal static class Mdm
{
	internal static Mds.BoneXform[] ReadPose( byte[] data, int frame = 0 )
	{
		var b = new Bin( data );
		int frames = b.I32( 72 ), bones = b.I32( 76 );
		if ( b.Str( 0, 4 ) != "MDXW" || b.I32( 4 ) != 2 || (uint)frame >= frames || bones is <= 0 or > 128 )
			return null;

		int stride = 52 + bones * 12;
		long offset = b.I32( 80 ) + (long)frame * stride;
		if ( offset < 0 || offset + stride > b.Length || !b.Has( b.I32( 84 ), bones * 80 ) )
			return null;

		return Mds.ReadPose( b, (int)offset, b.I32( 84 ), bones );
	}

	internal static ModelData Load( byte[] data, Mds.BoneXform[] bones, string name )
	{
		var b = new Bin( data );
		if ( bones is null || !b.Has( 0, 100 ) || b.Str( 0, 4 ) != "MDMW" || b.I32( 4 ) != 3 )
			return null;

		var model = new ModelData { Name = name };
		int surface = b.I32( 84 );
		for ( int i = 0; i < b.I32( 80 ); i++ )
		{
			if ( !b.Has( surface, 176 ) ) return null;
			int size = b.I32( surface + 172 );
			if ( size < 176 || !b.Has( surface, size ) ) return null;
			var mesh = new ModelSurface
			{
				Name = b.Str( surface + 4, 64 ),
				Shader = PathUtil.StripExtensionIfImage( PathUtil.Normalize( b.Str( surface + 68, 64 ) ) ),
			};

			int vertex = surface + b.I32( surface + 148 );
			for ( int v = 0; v < b.I32( surface + 144 ); v++ )
			{
				if ( !b.Has( vertex, 24 ) ) return null;
				var normal = b.V3( vertex );
				var uv = b.V2( vertex + 12 );
				int weights = b.I32( vertex + 20 );
				vertex += 24;
				if ( weights < 1 || weights > (surface + size - vertex) / 20 ) return null;
				var position = Vector3.Zero;
				var influences = new ModelVertex { TexCoord = uv };
				for ( int w = 0; w < weights; w++, vertex += 20 )
				{
					int index = b.I32( vertex );
					if ( (uint)index >= bones.Length ) return null;
					var bone = bones[index];
					position += (Rotate( bone.Axis, b.V3( vertex + 8 ) ) + bone.Translation) * b.F32( vertex + 4 );
					// Retain the four largest influences supported by the renderer.
					int id = index;
					float weight = b.F32( vertex + 4 );
					Insert( ref influences.B0, ref influences.W0, ref id, ref weight );
					Insert( ref influences.B1, ref influences.W1, ref id, ref weight );
					Insert( ref influences.B2, ref influences.W2, ref id, ref weight );
					Insert( ref influences.B3, ref influences.W3, ref id, ref weight );
					if ( w == 0 ) normal = Rotate( bone.Axis, normal );
				}
				influences.Position = position;
				influences.Normal = normal.Normal;
				mesh.Vertices.Add( influences );
			}

			int tris = b.I32( surface + 152 ), indices = surface + b.I32( surface + 156 );
			if ( tris < 0 || tris > (surface + size - indices) / 12 || indices < surface ) return null;
			for ( int j = 0; j < tris * 3; j++ )
			{
				int index = b.I32( indices + j * 4 );
				if ( (uint)index >= mesh.Vertices.Count ) return null;
				mesh.Indices.Add( index );
			}
			model.Surfaces.Add( mesh );
			surface += size;
		}

		int tag = b.I32( 92 );
		for ( int i = 0; i < b.I32( 88 ); i++ )
		{
			if ( !b.Has( tag, 128 ) ) return null;
			int index = b.I32( tag + 100 ), size = b.I32( tag + 124 );
			if ( (uint)index >= bones.Length || size < 128 || !b.Has( tag, size ) ) return null;
			var bone = bones[index];
			model.Tags.Add( new()
			{
				Name = b.Str( tag, 64 ),
				ParentBone = index,
				Origin = bone.Translation + Rotate( bone.Axis, b.V3( tag + 104 ) ),
				Axis = new() { Forward = Rotate( bone.Axis, b.V3( tag + 64 ) ), Left = Rotate( bone.Axis, b.V3( tag + 76 ) ), Up = Rotate( bone.Axis, b.V3( tag + 88 ) ) },
			} );
			tag += size;
		}
		return model;
	}

	static void Insert( ref int bone, ref float weight, ref int incomingBone, ref float incomingWeight )
	{
		if ( incomingWeight <= weight ) return;
		(bone, incomingBone) = (incomingBone, bone);
		(weight, incomingWeight) = (incomingWeight, weight);
	}

	static Vector3 Rotate( Axis a, Vector3 v ) => new( v.Dot( a.Forward ), v.Dot( a.Left ), v.Dot( a.Up ) );
}
