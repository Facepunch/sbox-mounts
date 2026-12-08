using System.IO;

namespace UnrealEngine2.Formats;

internal sealed record UnrealMeshPhysics( UnrealMeshPhysics.Sphere[] Spheres, UnrealMeshPhysics.Box[] Boxes, UnrealMeshPhysics.Cylinder[] Cylinders, UnrealMeshPhysics.Convex[] Hulls )
{
	internal readonly record struct Frame( Vector3 X, Vector3 Y, Vector3 Z, Vector3 Origin );
	internal readonly record struct Sphere( Frame Frame, float Radius );
	internal readonly record struct Box( Frame Frame, Vector3 Size );
	internal readonly record struct Cylinder( Frame Frame, float Radius, float Height );
	internal readonly record struct Convex( Frame Frame, Vector3[] Points );

	public static UnrealMeshPhysics Read( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var reader = new ExportReader( stream, package, export );
		while ( reader.ReadTag( out var tag ) ) stream.Position = tag.End;
		reader.Skip( 36 ); // Inertia tensor and center of mass in Karma units.
		var shapes = new UnrealMeshPhysics(
			reader.ReadArray( 68, () => new Sphere( ReadFrame(), reader.ReadSingle() ) ),
			reader.ReadArray( 76, () => new Box( ReadFrame(), reader.ReadVector() ) ),
			reader.ReadArray( 72, () => new Cylinder( ReadFrame(), reader.ReadSingle(), reader.ReadSingle() ) ),
			reader.ReadArray( 65, () => new Convex( ReadFrame(), reader.ReadArray( 12, reader.ReadVector ) ) ) );
		if ( stream.Position != reader.End ) throw new InvalidDataException( "Unexpected mesh physics data." );
		return shapes;

		Frame ReadFrame() => new( Row(), Row(), Row(), Row() );

		Vector3 Row()
		{
			var row = reader.ReadVector();
			reader.ReadSingle();
			return row;
		}
	}
}
