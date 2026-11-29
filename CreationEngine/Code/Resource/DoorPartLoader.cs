using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Builds the model of a part of a door.
/// </summary>
/// <param name="entry">The door's NIF.</param>
/// <param name="door">The door.</param>
/// <param name="part">The part, or -1 for what doesn't move.</param>
public sealed class DoorPartLoader( ArchiveEntry entry, NifDoor door, int part ) : ModelLoader( entry )
{
	protected override NifScene ReadScene( NifFile file ) => door.OpenPart( file, part );

	/// <summary>The path of a part's model.</summary>
	/// <param name="path">The path of the door's NIF.</param>
	/// <param name="part">The part, or -1 for what doesn't move.</param>
	public static string ModelPath( string path, int part ) => $"doors/{(part < 0 ? "frame" : $"part{part}")}/{path}";
}
