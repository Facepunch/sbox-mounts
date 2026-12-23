namespace Marathon;

/// <summary>
/// What the mount has to search the packages for: which models can be shown, which gear part owns
/// each, and which are guns or have a skeleton. It only changes when the game is patched, so it
/// is kept in the engine's cache folder between launches.
/// </summary>
internal sealed class MountIndex
{
	/// <summary>Raise when what is stored, or how it is found, changes.</summary>
	const int Version = 1;

	/// <summary>Models with something solid to show.</summary>
	public readonly HashSet<uint> Visible = new();

	/// <summary>Model -> the gear part that owns it.</summary>
	public readonly Dictionary<uint, uint> Owners = new();

	/// <summary>Models of the gear parts, with the part's slot type and the model's size in inches.</summary>
	public readonly List<(uint Model, uint Slot, Vector3 Size)> Gear = new();

	/// <summary>Skinned models and the part holding a skeleton with as many bones.</summary>
	public readonly List<(uint Model, uint Rig)> Skinned = new();

	/// <summary>Names this set of packages: it changes with every patch.</summary>
	internal static string Key( IEnumerable<Tiger.TigerPackage> packages )
	{
		// FNV-1a over every package's identity and patch.
		ulong hash = 14695981039346656037;
		void Add( ulong v ) => hash = (hash ^ v) * 1099511628211;
		foreach ( var p in packages.OrderBy( p => p.PackageId ) )
		{
			Add( p.PackageId );
			Add( p.PatchId );
			Add( p.GroupId );
			Add( (ulong)p.Entries.Length );
			Add( (ulong)p.Blocks.Length );
		}
		return $"{hash:x16}";
	}

	public static MountIndex Load( IEnumerable<Tiger.TigerPackage> packages )
	{
		try
		{
			if ( FileSystem.Cache?.Get( $"marathon-index-{Version}-{Key( packages )}" ) is not { Length: > 16 } data ) return null;
			using var r = new BinaryReader( new MemoryStream( data ) );
			var index = new MountIndex();
			for ( int n = r.ReadInt32(); n > 0; n-- ) index.Visible.Add( r.ReadUInt32() );
			for ( int n = r.ReadInt32(); n > 0; n-- ) index.Owners[r.ReadUInt32()] = r.ReadUInt32();
			for ( int n = r.ReadInt32(); n > 0; n-- ) index.Gear.Add( (r.ReadUInt32(), r.ReadUInt32(), new Vector3( r.ReadSingle(), r.ReadSingle(), r.ReadSingle() )) );
			for ( int n = r.ReadInt32(); n > 0; n-- ) index.Skinned.Add( (r.ReadUInt32(), r.ReadUInt32()) );
			return index;
		}
		catch ( Exception e )
		{
			Log.Info( $"Marathon: searching the packages again ({e.Message})" );
			return null;
		}
	}

	public void Save( IEnumerable<Tiger.TigerPackage> packages )
	{
		try
		{
			using var stream = new MemoryStream();
			using var w = new BinaryWriter( stream );
			w.Write( Visible.Count );
			foreach ( var model in Visible ) w.Write( model );
			w.Write( Owners.Count );
			foreach ( var (model, part) in Owners ) { w.Write( model ); w.Write( part ); }
			w.Write( Gear.Count );
			foreach ( var (model, slot, size) in Gear ) { w.Write( model ); w.Write( slot ); w.Write( size.x ); w.Write( size.y ); w.Write( size.z ); }
			w.Write( Skinned.Count );
			foreach ( var (model, rig) in Skinned ) { w.Write( model ); w.Write( rig ); }
			w.Flush();
			FileSystem.Cache?.Set( $"marathon-index-{Version}-{Key( packages )}", stream.ToArray() );
		}
		catch ( Exception e )
		{
			Log.Info( $"Marathon: couldn't keep the index: {e.Message}" );
		}
	}
}
