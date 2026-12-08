using System.IO;

namespace UnrealEngine2.Formats;

internal sealed class UnrealPlacedActor
{
	public Vector3 Location, PrePivot;
	public Rotation Rotation = Rotation.Identity;
	public Vector3 Scale = Vector3.One;
	public int StaticMesh, StaticMeshInstance, ZoneActor, KarmaParams;
	public int[] Skins = [];
	public byte Zone;
	public bool Hidden, Collides = true, BlocksActors = true, Enabled = true;

	public UnrealPlacedActor( Stream stream, UnrealPackage package, UnrealPackage.Export export, float drawScale = 1, System.Action<ExportReader, PropertyTag> readExtra = null )
	{
		using var reader = new ExportReader( stream, package, export );
		reader.ReadActorHeader( export );
		while ( reader.ReadTag( out var tag ) )
		{
			switch ( tag.Name )
			{
				case "Location": Location = reader.ReadVector(); break;
				case "Region":
					while ( reader.ReadTag( tag, out var field ) )
					{
						if ( field.Name == "Zone" ) ZoneActor = reader.ReadIndex();
						if ( field.Name == "ZoneNumber" ) Zone = reader.ReadByte();
						stream.Position = field.End;
					}
					break;
				case "Rotation": Rotation = reader.ReadRotator().ToRotation(); break;
				case "PrePivot": PrePivot = reader.ReadVector(); break;
				case "DrawScale": drawScale = reader.ReadSingle(); break;
				case "DrawScale3D": Scale = reader.ReadVector(); break;
				case "Skins": Skins = reader.ReadArray( tag, reader.ReadIndex ); break;
				case "KParams": KarmaParams = reader.ReadIndex(); break;
				case "StaticMeshInstance": StaticMeshInstance = reader.ReadIndex(); break;
				case "StaticMesh": StaticMesh = reader.ReadIndex(); break;
				case "bHidden": Hidden = tag.BoolValue; break;
				case "bCollideActors": Collides = tag.BoolValue; break;
				case "bBlockActors": BlocksActors = tag.BoolValue; break;
				case "bEnabled": Enabled = tag.BoolValue; break;
				default: readExtra?.Invoke( reader, tag ); break;
			}
			stream.Position = tag.End;
		}
		Scale *= drawScale;
	}
}
