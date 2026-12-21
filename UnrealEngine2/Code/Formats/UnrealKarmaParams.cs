using System.IO;

namespace UnrealEngine2.Formats;

internal sealed class UnrealKarmaParams
{
	public float Mass = 1, LinearDamping = 0.2f, AngularDamping = 0.2f;
	public float Friction = 0.7f, Restitution = 0.3f;
	public bool StartEnabled;

	public UnrealKarmaParams( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var reader = new ExportReader( stream, package, export );
		while ( reader.ReadTag( out var tag ) )
		{
			switch ( tag.Name )
			{
				case "KMass": Mass = reader.ReadSingle(); break;
				case "KLinearDamping": LinearDamping = reader.ReadSingle(); break;
				case "KAngularDamping": AngularDamping = reader.ReadSingle(); break;
				case "KFriction": Friction = reader.ReadSingle(); break;
				case "KRestitution": Restitution = reader.ReadSingle(); break;
				case "KStartEnabled": StartEnabled = tag.BoolValue; break;
			}
			stream.Position = tag.End;
		}
	}
}
