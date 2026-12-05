using System;
using System.Threading;

namespace Source1;

public abstract partial class SourceGameMount
{
	internal static readonly IReadOnlySet<string> CommonPlayerStarts = new HashSet<string>( ["info_player_start", "info_player_deathmatch", "info_player_counterterrorist", "info_player_terrorist", "info_player_teamspawn"], StringComparer.OrdinalIgnoreCase );
	internal virtual IEnumerable<string> PlayerStartClasses => [];
	internal IReadOnlySet<string> PlayerStarts { get; private set; } = CommonPlayerStarts;

	internal virtual string TriggerTag( string className ) => null;
	internal virtual (string Model, Func<GameObject, Component> Configure)? MapPickup( string className ) => null;
	/// <summary>Whether a map entity of a game's own class is placed as the model it names. Asked with the class in lower case.</summary>
	internal virtual bool IsMapProp( string className ) => false;

	internal static string GetMapPakRoot( string path ) => $"{Path.ChangeExtension( path, null )}/pak/";

	internal virtual BspFormat CreateMapFormat() => BspFormat.Default;
	internal virtual string MapEntityPatchPath( string map ) => null;
	private SourceFile? FindEntityPatch( FileIndex files, string map ) =>
		MapEntityPatchPath( map ) is { } path && files.Files.TryGetValue( path, out var file ) ? file : null;
	internal BspFormat MapFormat { get { lock ( indexLock ) return index.MapFormat; } }

	private sealed class MapImportEntry( SourceFile file, BspFormat format, IReadOnlySet<string> playerStarts, SourceFile? entityPatch )
	{
		public readonly Lazy<BspFile> Data = new( () =>
		{
			using var stream = file.Open();
			using var patch = entityPatch?.Open();
			return new BspFile( stream, format, playerStarts, patch );
		} );
		public int Users;
	}

	internal sealed class MapImport( BspFile data, Action release ) : IDisposable
	{
		public BspFile Data { get; } = data;
		private Action release = release;
		public void Dispose() => Interlocked.Exchange( ref release, null )?.Invoke();
	}

	internal MapImport BeginMapImport( string path )
	{
		var files = AcquireIndex();
		MapImportEntry entry;
		string filename;
		try
		{
			lock ( indexLock )
			{
				filename = ResolveContentFile( files, path );
				if ( !files.MapImports.TryGetValue( filename, out entry ) )
					files.MapImports.Add( filename, entry = new MapImportEntry( files.Files[filename], files.MapFormat, PlayerStarts, FindEntityPatch( files, filename ) ) );
				entry.Users++;
			}
		}
		catch
		{
			files.Dispose();
			throw;
		}

		void Release()
		{
			lock ( indexLock )
				if ( --entry.Users == 0 )
					files.MapImports.Remove( filename );
			files.Dispose();
		}
		try
		{
			return new MapImport( entry.Data.Value, Release );
		}
		catch
		{
			Release();
			throw;
		}
	}

	private void IndexMapPaks( FileIndex files )
	{
		var maps = files.Resources.Where( resource => resource.Factory.Type == ResourceType.Scene ).ToArray();
		foreach ( var map in maps )
		{
			BspPakArchive indexed;
			BspPakArchive package = null;
			Stream stream = null;
			try
			{
				stream = files.Files[map.Path].Open();
				var header = new BspHeader( stream, files.MapFormat );
				using var patch = FindEntityPatch( files, map.Path )?.Open();
				var entities = BspFile.ReadMapEntities( stream, header, patch );
				var mapRoot = GetMapPakRoot( map.Path );
				foreach ( var entity in entities )
					if ( entity.Get( "classname" ) is "infodecal" or "info_projecteddecal"
						&& !string.IsNullOrWhiteSpace( entity.Get( "texture" ) ) )
						files.MapDecals.Add( (VmtFile.NormalizePath( entity.Get( "texture" ), ".vmt" ), mapRoot) );
				package = new BspPakArchive( stream, files.Files[map.Path].Open, header );
				stream = null;
				files.Packages.Add( package );
				indexed = package;
				package = null;
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				var diagnostic = $"{map.Path}: BSP pak was not indexed: {e.Message}";
				files.Errors.Add( diagnostic );
				Log.Trace( diagnostic );
				continue;
			}
			finally
			{
				package?.Dispose();
				stream?.Dispose();
			}
			files.MapFormat.IndexMap( map.Path, files.Files );
			var root = GetMapPakRoot( map.Path );
			files.ContentParents.Add( root, GetContentRoot( map.Path, "maps" ) );
			foreach ( var path in indexed.GetFilePaths() )
			{
				files.Add( $"{root}{path}", new SourceFile( path, indexed ) );
				if ( path.StartsWith( "sound/", StringComparison.OrdinalIgnoreCase ) )
					files.PackedAudioRoots.Add( root );
			}
		}
	}
}
