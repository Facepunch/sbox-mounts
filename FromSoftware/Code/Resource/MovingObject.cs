using System;

namespace FromSoftware;

/// <summary>An object with its skeleton and animations, for those that people can move.</summary>
class MovingObjectLoader( string file, string[] textureFolders ) : ResourceLoader<GameMount>
{
	public const string Suffix = "_moving";

	/// <summary>For those without animations. Some cutscenes move their bones, such as the rat of the first one.</summary>
	public const string JointedSuffix = "_jointed";

	const string AnimationsEnd = ".anibnd", PiecesEnd = "_1.anibnd";

	public static string ClipName( int number ) => $"a00_{number:0000}";

	/// <summary>The animations of an object. Those of its broken version are in another file.</summary>
	static Bnd3.Entry Find( ArchiveData data ) => Bnd3.Read( data ).FirstOrDefault( x => x.Name.EndsWith( AnimationsEnd, StringComparison.OrdinalIgnoreCase ) && !x.Name.EndsWith( PiecesEnd, StringComparison.OrdinalIgnoreCase ) );

	/// <summary>Whether it has a skeleton to move. A few archives of animations have nothing in them.</summary>
	public static bool Exists( ArchiveData data )
	{
		if ( !Bnd3.IsBnd3( data ) || Find( data ) is not { Name: not null } entry ) return false;
		using var archive = ArchiveData.Open( new MemoryStream( data.Slice( entry.Offset, entry.Size ).ToArray() ) );
		return Bnd3.Read( archive ).Any( x => x.Name.EndsWith( "skeleton.hkx", StringComparison.OrdinalIgnoreCase ) );
	}

	protected override object Load()
	{
		var builder = Model.Builder.WithName( Path );
		using var data = Host.OpenArchive( file );
		if ( GameMount.ReadModel( data ) is not { } model ) return builder.Create();

		var entry = Find( data );
		if ( !Exists( data ) )
		{
			AddBody( HavokSkeleton.Of( model ) );
			return builder.Create().KeepMaterials();
		}

		using var archive = ArchiveData.Open( new MemoryStream( data.Slice( entry.Offset, entry.Size ).ToArray() ) );
		var (skeleton, clips) = CharacterRig.ReadFiles( archive );
		skeleton = CharacterRig.Bind( CharacterRig.Arrange( skeleton, model ), model );
		AddBody( skeleton );
		CharacterRig.AddClips( builder, skeleton, archive, clips, _ => false, file );
		return builder.Create().KeepMaterials();

		void AddBody( HavokSkeleton joints )
		{
			var bones = CharacterRig.MapBones( joints, model );
			CharacterRig.AddBones( builder, joints, model, bones );
			ModelMeshes.Add( builder, model, new MaterialLibrary( Host, Path, textureFolders ), model.Meshes.Select( x => x.Vertices.Select( y => ModelMeshes.Convert( y, bones ) ).ToArray() ).ToArray() );
		}
	}
}
