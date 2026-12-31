using IWEngine.CallOfDuty4.Formats;

namespace IWEngine.CallOfDuty4;

// What an extra game type can bring along, see Match.Extra.cs
public sealed partial class GameMount
{
	/// <summary>After the game's own things were found.</summary>
	partial void CollectExtra( Dictionary<string, ModelLoader> found );
	partial void RegisterExtra( MountContext context );
	partial void ForgetExtra();
	/// <summary>Where a zone is that isn't the game's.</summary>
	partial void FindExtraZone( string name, ref BaseFileSystem files, ref string path );
	/// <summary>Files that the game's archives don't have.</summary>
	partial void ReadExtraFile( string path, ref byte[] data );
	partial void HasExtraFile( string path, ref bool has );
}
