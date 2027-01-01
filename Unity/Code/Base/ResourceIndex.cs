namespace Unity;

internal static class ResourceIndex
{
	internal enum Kind : byte { Texture, Material, Sound, Model, Character, Rig, Mesh, Scene }
	internal readonly record struct Entry( string File, long Id, Kind Kind, string Name, string Parent = null, int Alias = -1, int Rig = -1 );

	// Unity assigns a new GUID to each player build. Object IDs and external references belong to that build.
	public static List<Entry> Get( GameMount mount, BaseFileSystem storage, string[] bundles )
	{
		var managers = mount.Data.File( "globalgamemanagers" );
		var settings = managers.All( ClassId.PlayerSettings ).First();
		var guid = Convert.ToHexString( managers.Open( settings.Id, 16 ).Take( 16 ) );
		var key = $"unity:{mount.Ident}:v14:{guid}";
		if ( bundles.Length > 0 )
		{
			var names = bundles.Select( path => $"{path}:{storage.FileSize( path )}" );
			var bytes = System.Text.Encoding.UTF8.GetBytes( string.Join( "\n", names ) );
			key += ":" + Convert.ToHexString( System.Security.Cryptography.SHA256.HashData( bytes ) );
		}
		try
		{
			if ( FileSystem.Cache.TryGet( key, out var bytes ) )
			{
				using var reader = new BinaryReader( new MemoryStream( bytes ) );
				var count = reader.ReadInt32();
				if ( count <= 0 || count > bytes.Length / 15 ) throw new InvalidDataException();
				var result = new List<Entry>( count );
				for ( int i = 0; i < count; i++ )
				{
					var file = reader.ReadString();
					var id = reader.ReadInt64();
					var kind = (Kind)reader.ReadByte();
					var name = reader.ReadString();
					var parent = kind == Kind.Character ? reader.ReadString() : null;
					int alias = reader.ReadInt32();
					int rig = kind == Kind.Character ? reader.ReadInt32() : -1;
					if ( kind > Kind.Scene || alias >= i || rig >= count ) throw new InvalidDataException();
					result.Add( new( file, id, kind, name, parent, alias, rig ) );
				}
				mount.BundledFiles = bundles.SelectMany( path => mount.Data.AddBundle( storage, path ) ).ToArray();
				return result;
			}
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException )
		{
			Log.Trace( e.Message );
		}

		var entries = Discover( mount, storage, managers, bundles );
		try
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter( stream );
			writer.Write( entries.Count );
			foreach ( var entry in entries )
			{
				writer.Write( entry.File );
				writer.Write( entry.Id );
				writer.Write( (byte)entry.Kind );
				writer.Write( entry.Name );
				if ( entry.Kind == Kind.Character ) writer.Write( entry.Parent ?? "" );
				writer.Write( entry.Alias );
				if ( entry.Kind == Kind.Character ) writer.Write( entry.Rig );
			}
			FileSystem.Cache.Set( key, stream.ToArray() );
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			Log.Trace( e.Message );
		}
		return entries;
	}

	static string FindScenePath( SerializedFile file, GameMount mount )
	{
		var manifest = mount.Data.File( file.Name + ".sharedAssets" );
		foreach ( var bundle in manifest.All( ClassId.AssetBundle ) )
		{
			try
			{
				var reader = bundle.Open();
				reader.String(); // m_Name
				reader.SkipArray( 12 ); // m_PreloadTable
				var keys = new List<string>();
				for ( int i = reader.Count( 4 ); i > 0; i-- )
				{
					keys.Add( reader.String() );
					reader.Skip( 20 );
				}
				var scene = keys.FirstOrDefault( k => k.EndsWith( ".unity", StringComparison.OrdinalIgnoreCase ) );
				if ( scene is not null ) return Path.GetFileNameWithoutExtension( scene );
				if ( keys.Count == 1 ) return keys[0].Replace( '\\', '/' ).Split( '/' )[^1];
			}
			catch ( InvalidDataException e )
			{
				Log.Trace( e.Message );
			}
		}
		return null;
	}

	static List<Entry> Discover( GameMount mount, BaseFileSystem storage, SerializedFile managers, string[] bundles )
	{
		var settings = managers.All( ClassId.BuildSettings ).First().Open();
		var scenes = settings.Array( settings.String );
		var entries = new List<Entry>();
		var models = new Dictionary<ModelKey, int>();
		var triangles = new Dictionary<ObjectRef, bool>();

		var bundled = bundles.SelectMany( path => mount.Data.AddBundle( storage, path ) ).ToArray();
		foreach ( var path in bundled )
		{
			if ( mount.Data.File( path ) is not { } f ) continue;
			var classes = f.Objects.Values.Select( o => o.Class ).Distinct().OrderBy( c => (int)c );
		}
		mount.BundledFiles = bundled;
		var bundledSet = new HashSet<string>( bundled, StringComparer.OrdinalIgnoreCase );
		var seenScenes = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		string[] files = ["globalgamemanagers.assets", "resources.assets", .. scenes.Select( ( _, i ) => $"sharedassets{i}.assets" ), .. bundled];
		foreach ( var path in files )
		{
			if ( mount.Data.File( path ) is not { } file ) continue;

			bool isBundledScene = bundledSet.Contains( path ) &&
			file.Objects.Values.Any( o => o.Class == ClassId.RenderSettings );

			if ( isBundledScene )
			{
				var name = Path.GetFileNameWithoutExtension( FindScenePath( file, mount ) ?? path );
				if ( mount.IsMap( name ) && seenScenes.Add( file.Name ) )
					entries.Add( new( file.Name, 0, Kind.Scene, name ) );
				continue;
			}

			foreach ( var (id, info) in file.Objects )
			{
				var kind = info.Class switch
				{
					ClassId.Texture2D or ClassId.Cubemap => Kind.Texture,
					ClassId.Material => Kind.Material,
					ClassId.AudioClip => Kind.Sound,
					_ => (Kind?)null
				};
				if ( kind is null ) continue;
				// The name is in the object header, never read the texture pixels or audio bank here.
				var header = kind == Kind.Sound ? file.Open( id ) : file.Header( id );
				var name = header.String();
				if ( kind == Kind.Sound && !AudioData.IsPcm( header ) ) continue;
				if ( kind == Kind.Texture )
				{
					header.Skip( file.Fields.TextureFlags( info.Class ) + 8 ); // flags, width and height
					if ( header.Int32() == 0 ) continue; // empty runtime font atlas
				}
				if ( kind == Kind.Material && mount.IsMarker( name ) ) mount.Markers.Add( new( file, id ) );
				entries.Add( new( path, id, kind.Value, name ) );
			}
			IndexModels( file, true );
		}

		for ( int i = 0; i < scenes.Length; i++ )
		{
			if ( mount.Data.File( $"level{i}" ) is not { } level ) continue;
			IndexModels( level, false );
			var name = Path.GetFileNameWithoutExtension( scenes[i] );
			if ( mount.IsMap( name ) ) entries.Add( new( level.Name, 0, Kind.Scene, name ) );
		}

		// Animated and physics prefabs can share the exact same skinned mesh. Never pair
		// different rigs by name or choose between ambiguous matches.
		var rigs = new Dictionary<ObjectRef, int>();
		foreach ( var (key, index) in models )
		{
			if ( key.Kind != Kind.Rig ) continue;
			foreach ( var mesh in key.Assets.Where( a => a.Class == ClassId.Mesh ) )
				if ( !rigs.TryAdd( mesh, index ) && rigs[mesh] != index ) rigs[mesh] = -1;
		}
		foreach ( var (key, index) in models )
		{
			if ( key.Kind != Kind.Character ) continue;
			int rig = -1;
			foreach ( var asset in key.Assets )
			{
				if ( !rigs.TryGetValue( asset, out int match ) || match < 0 ) continue;
				if ( rig >= 0 && rig != match )
				{
					rig = -1;
					break;
				}
				rig = match;
			}
			entries[index] = entries[index] with { Rig = rig };
		}
		return entries;

		bool HasTriangles( ObjectRef asset )
		{
			if ( asset.Class != ClassId.Mesh ) return false;
			if ( !triangles.TryGetValue( asset, out bool visible ) )
				triangles[asset] = visible = asset.File.HasTriangles( asset.Id );
			return visible;
		}

		void IndexModels( SerializedFile file, bool prefab )
		{
			using var scan = file.Scan();
			foreach ( var root in SceneNode.Roots( file ) )
			{
				if ( !mount.IsModel( root.Name ) || (!prefab && !root.IsActive) ) continue;
				foreach ( var (node, kind, key) in ModelSource.Find( mount, root, prefab ) )
				{
					int alias = models.GetValueOrDefault( key, -1 );
					if ( alias < 0 )
					{
						if ( !key.Assets.Any( HasTriangles ) ) continue;
						models.Add( key, entries.Count );
					}
					else if ( !ModelSource.IsSeparate( node ) ) continue;
					var name = node.Name;
					int end = name.LastIndexOf( " (", StringComparison.Ordinal );
					if ( end > 0 && name.EndsWith( ')' ) && name.AsSpan( end + 2, name.Length - end - 3 ).IndexOfAnyExceptInRange( '0', '9' ) < 0 )
						name = name[..end];
					entries.Add( new( file.Name, node.Object.Id, kind, name, kind == Kind.Character ? node.Parent?.Name : null, alias ) );
				}
			}
		}
	}
}
