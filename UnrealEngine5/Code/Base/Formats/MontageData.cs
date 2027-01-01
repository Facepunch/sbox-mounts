namespace UnrealEngine5;

internal sealed class MontageData
{
	public readonly record struct Segment( int Slot, string Animation, float Start, float From, float To, float Rate, int Loops );
	public readonly List<Segment> Segments = new();
	public readonly List<AnimationData.Notify> Notifies = new();
	public float Length, Rate = 1;
	public string Skeleton;

	public MontageData( PackageData package )
	{
		var r = package.Open( package.Root );
		foreach ( int field in r.Properties() )
		{
			switch ( field )
			{
				case 0: case 1: r.Byte(); break;
				case 2: case 4:
					foreach ( int p in r.Properties() ) r.Take( p == 2 ? 1 : 4 );
					break;
				case 6: case 16: case 17: r.Int32(); break;
				case 10:
					int sections = r.Count( 2 );
					for ( int i = 0; i < sections; i++ )
						foreach ( int p in r.Properties() )
							if ( p == 3 ) r.SkipArray( 4 ); else r.Take( p is 0 or 2 ? 8 : p is 7 or 8 ? 1 : 4 );
					break;
				case 11:
					int slots = r.Count( 2 );
					for ( int i = 0; i < slots; i++ )
						foreach ( int p in r.Properties() )
							if ( p == 0 ) r.Take( 8 ); else ReadTrack( package, r, i );
					break;
				case 19:
					int markers = r.Count( 2 );
					for ( int i = 0; i < markers; i++ )
						foreach ( int p in r.Properties() ) r.Take( p == 2 ? 1 : 4 );
					break;
				case 20: r.SkipArray( 4 ); break;
				case 21:
					foreach ( int p in r.Properties() )
					{
						if ( p != 2 ) { r.Float(); continue; }
						int count = r.Count( 2 );
						for ( int i = 0; i < count; i++ )
							foreach ( int _ in r.Properties() ) r.Float();
					}
					break;
				case 23: AnimationData.ReadNotifies( package, r, Notifies ); break;
				case 24: Length = r.Float(); break;
				case 25: Rate = r.Float(); break;
				case 26: r.Byte(); break;
				case 27: return; // Montage curves precede the rig. Non-empty tracks already identify it via their clips.
				case 28: Skeleton = package.Reference( r.Int32() ); return;
				default: throw new NotSupportedException( $"Unsupported montage field {field}." );
			}
		}
	}

	void ReadTrack( PackageData package, UnrealReader r, int slot )
	{
		foreach ( int _ in r.Properties() )
		{
			int count = r.Count( 2 );
			for ( int i = 0; i < count; i++ )
			{
				var segment = new Segment( slot, null, 0, 0, 0, 1, 1 );
				foreach ( int field in r.Properties() )
					segment = field switch
					{
						0 => segment with { Animation = package.Reference( r.Int32() ) },
						1 => segment with { Start = r.Float() },
						2 => segment with { From = r.Float() },
						3 => segment with { To = r.Float() },
						4 => segment with { Rate = r.Float() },
						5 => segment with { Loops = r.Int32() },
						_ => throw new InvalidDataException( "Invalid montage segment." )
					};
				Segments.Add( segment );
			}
		}
	}
}
