using System.IO;

namespace UnrealEngine2.Formats;

internal sealed record UnrealSkeletalMesh( Vector3 Scale, Vector3 Origin, (int Pitch, int Yaw, int Roll) Rotation, float LodModelScale, float LodStrength,
	int[] Textures, int[] MaterialSlots, UnrealSkeletalMesh.Bone[] Bones, int Animation, UnrealSkeletalMesh.Attachment[] Attachments, UnrealSkeletalMesh.Lod[] Levels )
{
	internal readonly record struct Bone( string Name, int Parent, Vector3 Position, Rotation Rotation );
	internal readonly record struct Attachment( string Alias, string Bone, Vector3 Origin, Vector3 XAxis, Vector3 YAxis, Vector3 ZAxis );
	internal readonly record struct RenderSection( int Material, int FirstFace, int FaceCount, int Bone, int MinVertex, int MaxVertex );
	internal sealed record Lod( byte[] SkinStream, byte[] SkinPoints, int SoftWedges, RenderSection[] SoftSections, byte[] SoftIndices,
		RenderSection[] RigidSections, byte[] RigidIndices, byte[] RigidVertices, float DistanceFactor, float Hysteresis );

	public static UnrealSkeletalMesh Read( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var r = new ExportReader( stream, package, export );
		while ( r.ReadTag( out var tag ) ) stream.Position = tag.End;
		r.Skip( 41 ); // Primitive bounds.
		int lodVersion = r.ReadInt32(); // LOD mesh version: 2 in POSTAL 2, 4 or later in UE2.5 games such as Killing Floor.
		r.ReadInt32(); // Legacy vertex count.
		r.SkipArray( 4 );
		var textures = r.ReadArray( 1, r.ReadIndex );
		var scale = r.ReadVector();
		var origin = r.ReadVector();
		var rotation = (r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
		r.SkipArray( 2 ); // Progressive mesh face levels, faces, wedge collapses and wedges.
		r.SkipArray( 8 );
		r.SkipArray( 2 );
		r.SkipArray( 10 );
		var materials = r.ReadArray( 8, () => { r.ReadUInt32(); return r.ReadInt32(); } );
		float lodModelScale = r.ReadSingle();
		r.Skip( 4 ); // Progressive mesh hysteresis.
		float lodStrength = r.ReadSingle();
		r.Skip( 12 ); // Minimum vertices, morph rate and depth offset.
		if ( lodVersion >= 3 )
		{
			r.ReadInt32(); // Has impostor.
			r.ReadIndex(); // Impostor sprite material.
			r.Skip( 12 + 12 + 12 + 4 + 12 ); // Impostor scale, rotation, location, colour, then space, draw and light modes.
		}
		if ( lodVersion >= 4 ) r.ReadSingle(); // Skin tessellation factor.
		r.SkipArray( 12 );
		var bones = r.ReadArray( 57, ReadBone );
		int animation = r.ReadIndex();
		r.ReadInt32(); // Skeletal depth.
		int weightGroups = r.ReadIndex();
		if ( weightGroups < 0 ) throw new InvalidDataException( "Invalid legacy weight count." );
		for ( int i = 0; i < weightGroups; i++ ) { r.SkipArray( 4 ); r.Skip( 4 ); }
		r.SkipArray( 4 );
		var aliases = r.ReadArray( 1, r.ReadObjectName );
		var attachmentBones = r.ReadArray( 1, r.ReadObjectName );
		int frame = 0;
		if ( aliases.Length != attachmentBones.Length ) throw new InvalidDataException( "Mismatched attachment names." );
		var attachments = r.ReadArray( 48, () =>
		{
			if ( frame >= aliases.Length ) throw new InvalidDataException( "Missing attachment name." );
			var attachment = new Attachment( aliases[frame], attachmentBones[frame], r.ReadVector(), r.ReadVector(), r.ReadVector(), r.ReadVector() );
			frame++;
			return attachment;
		} );
		if ( frame != aliases.Length ) throw new InvalidDataException( "Missing attachment frame." );
		var levels = r.ReadArray( 1, ReadLevel );
		return new( scale, origin, rotation, lodModelScale, lodStrength, textures, materials, bones, animation, attachments, levels );

		Bone ReadBone()
		{
			var name = r.ReadObjectName();
			r.ReadUInt32(); // Flags.
			var orientation = r.ReadRotation();
			var position = r.ReadVector();
			r.Skip( 20 ); // Bone length, size and child count.
			return new( name, r.ReadInt32(), position, orientation );
		}

		Lod ReadLevel()
		{
			var skinStream = r.ReadBlock( 4 );
			var skinPoints = r.ReadBlock( 16 );
			int softWedges = r.ReadInt32();
			var softSections = r.ReadArray( 18, ReadSection );
			var rigidSections = r.ReadArray( 18, ReadSection );
			var softIndices = r.ReadBlock( 2 );
			r.Skip( 4 );
			var rigidIndices = r.ReadBlock( 2 );
			r.Skip( 16 ); // Index revision and rigid vertex stream header.
			var rigidVertices = r.ReadBlock( 32 );

			// The runtime buffers already contain the weights, UVs, faces and positions.
			// Seek past the editor copies, which can also be empty in cooked packages.
			r.SkipLazyArray( 8 );
			r.SkipLazyArray( 10 );
			r.SkipLazyArray( 8 );
			r.SkipLazyArray( 12 );
			float distance = r.ReadSingle(), hysteresis = r.ReadSingle();
			r.Skip( 16 );
			return new( skinStream, skinPoints, softWedges, softSections, softIndices, rigidSections, rigidIndices, rigidVertices, distance, hysteresis );
		}

		RenderSection ReadSection()
		{
			int material = r.ReadUInt16();
			r.ReadUInt16(); // First skin-stream index.
			int minVertex = r.ReadUInt16(), maxVertex = r.ReadUInt16();
			r.ReadUInt16(); // Skin-stream index count.
			int bone = r.ReadUInt16();
			r.Skip( 2 );
			return new( material, r.ReadUInt16(), r.ReadUInt16(), bone, minVertex, maxVertex );
		}
	}
}
