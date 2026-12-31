namespace Source1;

partial class BspFile
{
	internal sealed class Overlay
	{
		public int Id, Texture, Order;
		public Vector3 Origin, U, V;
		public Vector2[] Corners;
		public Vector2 MinUV, MaxUV;
	}

	internal readonly Dictionary<int, List<Overlay>> FaceOverlays = [];

	void ReadOverlays( byte[] data )
	{
		using var reader = new BinaryReader( new MemoryStream( data ) );
		for ( int offset = 0; offset + 352 <= data.Length; offset += 352 )
		{
			reader.BaseStream.Position = offset;
			var id = reader.ReadInt32();
			int texInfo = reader.ReadInt16();
			int flags = reader.ReadUInt16();
			int count = flags & 0x3fff;
			if ( count is 0 or > 64 || (uint)texInfo >= TexInfos.Length || (uint)TexInfos[texInfo].TexData >= TexDatas.Length )
				continue;

			reader.BaseStream.Position = offset + 264;
			float u0 = reader.ReadSingle(), u1 = reader.ReadSingle(), v0 = reader.ReadSingle(), v1 = reader.ReadSingle();
			var p0 = ReadVector(); var p1 = ReadVector(); var p2 = ReadVector(); var p3 = ReadVector();
			var origin = ReadVector();
			var normal = ReadVector();
			var u = new Vector3( p0.z, p1.z, p2.z );
			var overlay = new Overlay
			{
				Id = id, Texture = TexInfos[texInfo].TexData, Order = flags >> 14, Origin = origin, U = u,
				V = Vector3.Cross( normal, u ).Normal * (p3.z == 1 ? -1 : 1),
				Corners = [new( p0.x, p0.y ), new( p1.x, p1.y ), new( p2.x, p2.y ), new( p3.x, p3.y )],
				MinUV = new( u0, v0 ), MaxUV = new( u1, v1 )
			};
			reader.BaseStream.Position = offset + 8;
			for ( int i = 0; i < count; ++i )
			{
				int face = reader.ReadInt32();
				if ( (uint)face >= Faces.Length ) continue;
				if ( !FaceOverlays.TryGetValue( face, out var list ) )
					FaceOverlays.Add( face, list = [] );
				list.Add( overlay );
			}
		}

		Vector3 ReadVector() => new( reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() );
	}
}
