namespace UnrealEngine5;

/// <summary>UE 5.1 cooked animation. Track offsets are relative to the keys, after the two offset tables.</summary>
internal sealed partial class AnimationData
{
	public string Skeleton;
	public float Length, Rate = 1;
	public byte Additive, RootLock;
	public bool RootMotion, ForceRootLock, Step;
	public int Frames;
	public readonly List<Notify> Notifies = new();
	public readonly record struct Notify( string Name, float Time, float Duration );

	readonly int[] bones, offsets, scales;
	readonly string[] curves;
	public IReadOnlyList<string> CurveNames => curves;
	readonly UnrealReader stream, curveData;
	readonly byte encoding, translation, rotation, scale;

	public AnimationData( PackageData package )
	{
		var r = package.Open( package.Root );
		foreach ( int field in r.Properties() )
		{
			switch ( field )
			{
				case 0: case 1: case 4: case 5: r.Int32(); break;
				case 2: Additive = r.Byte(); break;
				case 3: r.Byte(); break;
				case 6: r.Take( 8 ); break;
				case 7: // Retarget source reference pose
					int count = r.Count( 2 );
					for ( int i = 0; i < count; i++ )
						foreach ( int component in r.Properties() ) r.Take( component == 0 ? 32 : 24 );
					break;
				case 8: Step = r.Byte() != 0; break;
				case 9: RootMotion = r.Byte() != 0; break;
				case 10: RootLock = r.Byte(); break;
				case 11: ForceRootLock = r.Byte() != 0; break;
				case 15: // Target frame rate. The compressed sample count can differ.
					foreach ( int _ in r.Properties() ) r.Int32();
					break;
				case 16: SkipAttributes( package, r ); break;
				case 17: ReadNotifies( package, r, Notifies ); break;
				case 18: Length = r.Float(); break;
				case 19: Rate = r.Float(); break;
				case 20: r.Byte(); break;
				case 22: Skeleton = package.Reference( r.Int32() ); break;
				case 24: r.SkipArray( 4 ); break;
				default: throw new NotSupportedException( $"Unsupported animation field {field}." );
			}
		}

		r.Take( 22 ); // Object GUID flag, virtual bone GUID and strip flags
		if ( r.Int32() != 1 ) throw new NotSupportedException( "Expected compressed animation." );
		r.Int32(); // Raw size
		bones = r.ReadIndices();
		curves = new string[r.Count( 8 )];
		for ( int i = 0; i < curves.Length; i++ ) curves[i] = package.Name( r );
		int bytes = r.Count();
		if ( r.Int32() != 0 ) throw new NotSupportedException( "External animation bulk data." );
		stream = r.Slice( bytes );
		r.String(); // Bone codec handle
		r.String(); // Curve codec path
		curveData = r.Slice( r.Count() );
		Frames = r.Int32();
		encoding = r.Byte();
		translation = r.Byte();
		rotation = r.Byte();
		scale = r.Byte();
		int size = r.Int32();
		int tracks = r.Int32();
		int scaleCount = r.Int32();
		int stride = r.Int32();
		int width = encoding == 2 ? 1 : 2;
		if ( encoding > 2 || Frames <= 0 || Frames > ushort.MaxValue || !(Length > 0) ||
			tracks != bones.Length * width * 2 || (scaleCount != 0 && (stride != width || scaleCount != bones.Length * width)) )
			throw new InvalidDataException( "Invalid animation track table." );
		offsets = stream.Indices( tracks );
		scales = stream.Indices( scaleCount );
		if ( size != stream.Remaining ) throw new InvalidDataException( "Invalid animation stream size." );
	}

	static void SkipAttributes( PackageData package, UnrealReader r )
	{
		if ( r.Int32() != 0 ) throw new NotSupportedException( "Removed animation attributes." );
		int count = r.Count( 40 );
		for ( int i = 0; i < count; i++ )
		{
			r.Take( 28 ); // Attribute and bone names, bone index, struct package
			var type = package.Name( r );
			r.String();
			if ( type != "IntegerAnimationAttribute" ) throw new NotSupportedException( type );
			int keys = r.Count( 26 );
			for ( int j = 0; j < keys; j++ )
			{
				r.Take( 24 ); // Time and struct path
				foreach ( int _ in r.Properties() ) r.Int32();
			}
		}
	}

	internal static void ReadNotifies( PackageData package, UnrealReader r, List<Notify> events )
	{
		int count = r.Count( 2 );
		for ( int i = 0; i < count; i++ )
		{
			string name = null;
			float time = 0, duration = 0;
			foreach ( int field in r.Properties() )
			{
				switch ( field )
				{
					case 4: name = package.Name( r ); break;
					case 7: duration = r.Float(); break;
					case 8:
						foreach ( int link in r.Properties() ) r.Take( link is 3 or 4 ? 1 : 4 );
						break;
					case 9: case 10: case 12: case 14: case 15: case 20: case 21: r.Byte(); break;
					case 24: time = r.Float(); break;
					default: r.Int32(); break;
				}
			}
			if ( !string.IsNullOrEmpty( name ) ) events.Add( new( name, time, duration ) );
		}
	}
}
