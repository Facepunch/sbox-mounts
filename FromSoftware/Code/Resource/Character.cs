using System;

namespace FromSoftware;

/// <summary>
/// A character with its skeleton, all of its animations under their own names, and joints to fall over with.
/// <paramref name="parts"/> has a bit for each optional part it has. Whoever shows it can hide them, see <see cref="MaterialLibrary"/>.
/// </summary>
class CharacterLoader( string character, ulong parts ) : ResourceLoader<GameMount>
{
	public static string AnimationsOf( string character ) => $"chr/{character}.anibnd.dcx";

	/// <summary>Where the numbers of animations end that go on for as long as someone stands, walks or runs.</summary>
	const int FirstAction = 700;

	protected override object Load()
	{
		Flver model;
		using ( var data = Host.OpenArchive( $"chr/{character}.chrbnd.dcx" ) ) model = GameMount.ReadModel( data );
		if ( model is null ) return Model.Builder.WithName( Path ).Create();

		ArchiveData archive = null;
		try
		{
			Dictionary<string, Bnd3.Entry> files;
			HavokSkeleton skeleton;
			try
			{
				archive = Host.OpenArchive( AnimationsOf( character ) );
				(skeleton, files) = CharacterRig.ReadFiles( archive );
			}
			catch ( Exception e )
			{
				// A statue is better than nothing
				Log.Warning( $"No skeleton of {character}: {e.Message}" );
				return ModelLoader.Build( Host, Path, model, TextureFolders, null, parts );
			}

			return Build( model, skeleton, archive, files );
		}
		finally
		{
			archive?.Dispose();
		}
	}

	/// <summary>People have so many animations that the game keeps them in files of their own: c0000_a00_lo, c0000_a2x.</summary>
	void AddMoreClips( ModelBuilder builder, HavokSkeleton skeleton, Dictionary<string, Bnd3.Entry> known )
	{
		var taken = new HashSet<string>( known.Keys, StringComparer.OrdinalIgnoreCase );
		foreach ( var file in Host.FilesLike( "chr", $"{character}_*.anibnd.dcx" ) )
		{
			try
			{
				using var archive = Host.OpenArchive( file );
				var clips = CharacterRig.ReadClips( archive );
				foreach ( var name in clips.Keys.Where( x => !taken.Add( x ) ).ToArray() ) clips.Remove( name );
				CharacterRig.AddClips( builder, skeleton, archive, clips, x => x < FirstAction, file );
			}
			catch ( Exception e )
			{
				Log.Warning( $"No animations of {file}: {e.Message}" );
			}
		}
	}

	string[] TextureFolders => [$"chr/{character}"];

	Model Build( Flver model, HavokSkeleton skeleton, ArchiveData archive, Dictionary<string, Bnd3.Entry> files )
	{
		var builder = Model.Builder.WithName( Path );
		skeleton = CharacterRig.Bind( CharacterRig.Arrange( skeleton, model ), model );
		var bones = CharacterRig.MapBones( skeleton, model );
		var meshes = model.Meshes.Select( x => x.Vertices.Select( y => ModelMeshes.Convert( y, bones ) ).ToArray() ).ToArray();
		CharacterRig.AddBones( builder, skeleton, model, bones );
		ModelMeshes.Add( builder, model, new MaterialLibrary( Host, Path, TextureFolders ), meshes, parts );
		if ( model.Meshes.Count == 0 ) ModelMeshes.AddNothing( builder );
		Ragdoll.Add( builder, skeleton, meshes.Where( ( _, i ) => !ModelMeshes.IsHidden( model.Materials[model.Meshes[i].Material].Name, parts ) ) );

		CharacterRig.AddClips( builder, skeleton, archive, files, x => x < FirstAction, character );
		AddMoreClips( builder, skeleton, files );
		return builder.Create().KeepMaterials();
	}
}
