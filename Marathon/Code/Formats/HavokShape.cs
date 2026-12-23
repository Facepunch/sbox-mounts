namespace Marathon.Formats;

/// <summary>
/// The game's collision (Havok "tagfiles"). The file names its types by numbers only; what each number
/// holds was worked out from the data. See docs/maps.md.
/// </summary>
internal sealed class HavokShape
{
	const int Placed = 569, PlacedInside = 558, Convex = 542, Rounded = 592, Triangle = 611, Points = 28, Faces = 545, FaceIndices = 22,
		MeshRoot = 596, Sections = 116, Primitives = 128, SharedIndices = 23, PackedPoints = 14, SharedPoints = 16;
	/// <summary>All of them name their points and faces in the same way.</summary>
	static bool IsConvex( int type ) => type is Convex or Rounded or Triangle;
	const int PlacedSize = 0x70, SectionSize = 0x60;

	readonly record struct Item( int Type, int At, int Count );

	readonly byte[] _d;
	readonly List<Item> _items = new();

	HavokShape( byte[] d ) => _d = d;

	/// <summary>Triangles, in metres.</summary>
	public sealed class Mesh
	{
		public readonly List<Vector3> Points = new();
		public readonly List<int> Indices = new();
	}

	static HavokShape Open( byte[] d )
	{
		var file = new HavokShape( d );
		int Big( int at ) => (d[at] << 24) | (d[at + 1] << 16) | (d[at + 2] << 8) | d[at + 3];
		int start = 4;
		while ( start + 4 < d.Length && start < 1024 && BitConverter.ToUInt32( d, start ) != 0x30474154 ) start += 4; // TAG0
		if ( start >= 1024 || start + 4 >= d.Length ) return null;

		int end = Math.Min( d.Length, start - 4 + (Big( start - 4 ) & 0x3FFFFFFF) ), data = 0;
		for ( int at = start + 4; at + 8 <= end; )
		{
			int size = Big( at ) & 0x3FFFFFFF;
			switch ( BitConverter.ToUInt32( d, at + 4 ) )
			{
				case 0x41544144: data = at + 8; break; // DATA
				case 0x58444E49: size = 8; break;      // INDX: its parts follow
				case 0x4D455449:                       // ITEM
					for ( int i = at + 8; i + 12 <= at + size; i += 12 )
						file._items.Add( new( BitConverter.ToInt32( d, i ) & 0xFFFFFF, data + BitConverter.ToInt32( d, i + 4 ), BitConverter.ToInt32( d, i + 8 ) ) );
					break;
			}
			if ( size < 8 ) break;
			at += size;
		}
		return file;
	}

	/// <summary>Every place a map puts a shape: the number of the shape, and where it stands.</summary>
	public static IEnumerable<(int Shape, Vector3 X, Vector3 Y, Vector3 Z, Vector3 Origin, Vector3 Scale)> Places( byte[] d )
	{
		if ( Open( d ) is not { } file ) yield break;
		foreach ( var item in file._items.Where( x => x.Type == Placed ) )
			for ( int i = 0; i < item.Count; i++ )
			{
				int at = item.At + i * PlacedSize;
				yield return ((int)(BitConverter.ToUInt32( d, at + 0x58 ) >> 18), TigerArray.Vector( d, at ), TigerArray.Vector( d, at + 0x10 ), TigerArray.Vector( d, at + 0x20 ),
					TigerArray.Vector( d, at + 0x30 ), TigerArray.Vector( d, at + 0x40 ));
			}
	}

	/// <summary>How far a shape reaches. Files with compressed triangles say so themselves; the others are small enough to read.</summary>
	public static BBox? Box( byte[] d )
	{
		if ( d is null || Open( d ) is not { } file ) return null;
		foreach ( var item in file._items )
			if ( item.Type == MeshRoot ) return new BBox( TigerArray.Vector( d, item.At + 0x30 ), TigerArray.Vector( d, item.At + 0x40 ) );
		return Read( d ) is { Points.Count: > 0 } mesh ? BBox.FromPoints( mesh.Points ) : null;
	}

	/// <summary>Everything solid in a shape file, as triangles.</summary>
	public static Mesh Read( byte[] d )
	{
		if ( d is null || Open( d ) is not { } file ) return null;
		var mesh = new Mesh();
		var inside = file._items.FindIndex( x => x.Type == PlacedInside );
		if ( inside >= 0 )
		{
			var item = file._items[inside];
			for ( int i = 0; i < item.Count; i++ )
			{
				int at = item.At + i * PlacedSize, shape = BitConverter.ToInt32( d, at + 0x50 );
				if ( shape <= 0 || shape >= file._items.Count || !IsConvex( file._items[shape].Type ) ) continue;
				Vector3 x = TigerArray.Vector( d, at ), y = TigerArray.Vector( d, at + 0x10 ), z = TigerArray.Vector( d, at + 0x20 ), origin = TigerArray.Vector( d, at + 0x30 ), scale = TigerArray.Vector( d, at + 0x40 );
				file.AddConvex( mesh, shape, p => origin + x * (p.x * scale.x) + y * (p.y * scale.y) + z * (p.z * scale.z) );
			}
		}
		else for ( int i = 0; i < file._items.Count; i++ ) if ( IsConvex( file._items[i].Type ) ) file.AddConvex( mesh, i, p => p );
		file.AddSections( mesh );
		return mesh;
	}

	void AddConvex( Mesh mesh, int item, Func<Vector3, Vector3> place )
	{
		// Its arrays are named by item number: planes, faces, the faces' points. The points are the item before the planes.
		int planes = BitConverter.ToInt32( _d, _items[item].At + 0x40 );
		Item Array( int i, int type ) => i > 0 && i < _items.Count && _items[i].Type == type ? _items[i] : default;
		var points = Array( planes - 1, Points );
		var faces = Array( BitConverter.ToInt32( _d, _items[item].At + 0x44 ), Faces );
		var indices = Array( BitConverter.ToInt32( _d, _items[item].At + 0x48 ), FaceIndices );
		if ( points.Count < 3 || faces.Count == 0 || indices.Count == 0 ) return;

		int first = mesh.Points.Count;
		for ( int i = 0; i < points.Count; i++ ) mesh.Points.Add( place( TigerArray.Vector( _d, points.At + i * 16 ) ) );
		for ( int f = 0; f < faces.Count; f++ )
		{
			int start = BitConverter.ToUInt16( _d, faces.At + f * 4 ), count = _d[faces.At + f * 4 + 2];
			if ( start + count > indices.Count ) continue;
			for ( int i = 2; i < count; i++ )
			{
				int a = _d[indices.At + start], b = _d[indices.At + start + i - 1], c = _d[indices.At + start + i];
				if ( a < points.Count && b < points.Count && c < points.Count ) { mesh.Indices.Add( first + a ); mesh.Indices.Add( first + b ); mesh.Indices.Add( first + c ); }
			}
		}
	}

	/// <summary>
	/// The compressed triangles. Sections hold up to 256 points: their own, packed in 32 bits within the
	/// section, then ones shared between sections, in 64 bits within the whole mesh.
	/// </summary>
	void AddSections( Mesh mesh )
	{
		Item Of( int type ) => _items.FirstOrDefault( x => x.Type == type );
		Item root = Of( MeshRoot ), sections = Of( Sections ), primitives = Of( Primitives ), sharedIndices = Of( SharedIndices ), packed = Of( PackedPoints ), shared = Of( SharedPoints );
		if ( root.Count == 0 || sections.Count == 0 || primitives.Count == 0 ) return;
		Vector3 low = TigerArray.Vector( _d, root.At + 0x30 ), size = TigerArray.Vector( _d, root.At + 0x40 ) - low;

		var points = new Dictionary<(bool Shared, int Index), int>();
		for ( int s = 0; s < sections.Count; s++ )
		{
			int at = sections.At + s * SectionSize;
			Vector3 offset = TigerArray.Vector( _d, at + 0x30 ), scale = TigerArray.Vector( _d, at + 0x3C );
			int firstPacked = BitConverter.ToInt32( _d, at + 0x48 ), firstShared = BitConverter.ToInt32( _d, at + 0x4C ), firstPrimitive = BitConverter.ToInt32( _d, at + 0x50 );
			int packedCount = _d[at + 0x58], primitiveCount = _d[at + 0x59];

			int Point( int index )
			{
				bool own = index < packedCount;
				int number = own ? firstPacked + index : firstShared + index - packedCount;
				if ( !own )
				{
					if ( number >= sharedIndices.Count ) return -1;
					number = BitConverter.ToUInt16( _d, sharedIndices.At + number * 2 );
				}
				if ( number >= (own ? packed.Count : shared.Count) ) return -1;
				if ( points.TryGetValue( (!own, number), out int known ) ) return known;
				Vector3 p;
				if ( own )
				{
					uint v = BitConverter.ToUInt32( _d, packed.At + number * 4 );
					p = offset + new Vector3( v & 0x7FF, (v >> 11) & 0x7FF, v >> 22 ) * scale;
				}
				else
				{
					ulong v = BitConverter.ToUInt64( _d, shared.At + number * 8 );
					p = low + new Vector3( (v & 0x1FFFFF) / 2097151f, ((v >> 21) & 0x1FFFFF) / 2097151f, (v >> 42) / 4194303f ) * size;
				}
				mesh.Points.Add( p );
				return points[(!own, number)] = mesh.Points.Count - 1;
			}

			void Add( int a, int b, int c )
			{
				if ( a < 0 || b < 0 || c < 0 || a == b || b == c || a == c ) return;
				mesh.Indices.Add( a ); mesh.Indices.Add( b ); mesh.Indices.Add( c );
			}

			for ( int i = 0; i < primitiveCount && firstPrimitive + i < primitives.Count; i++ )
			{
				int q = primitives.At + (firstPrimitive + i) * 4;
				int a = _d[q], b = _d[q + 1], c = _d[q + 2], e = _d[q + 3];
				if ( b == c && c == e ) continue; // stands for one of the convex shapes placed inside
				Add( Point( a ), Point( b ), Point( c ) );
				if ( e != c ) Add( Point( a ), Point( c ), Point( e ) );
			}
		}
	}
}
