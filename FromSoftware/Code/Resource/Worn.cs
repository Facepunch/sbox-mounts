using System;

namespace FromSoftware;

/// <summary>
/// Armor, hair and faces with the bones of a human, to be merged with <c>characters/human</c> or anyone else whose bones have the same names.
/// What other pieces can cover, such as hair under a helmet, can be hidden: see <see cref="MaterialLibrary"/>.
/// </summary>
class WornLoader( string file, string[] textureFolders ) : ResourceLoader<GameMount>
{
	public const string Suffix = "_worn";

	const string Human = "c0000";

	/// <summary>Head, body, arms, legs, hair, faces, and the head behind a face.</summary>
	static readonly string[] Kinds = ["HD", "BD", "AM", "LG", "HR", "FC", "FG"];

	/// <summary>Whether a model, given by its file without the extension, is worn: parts/HD_M_1234.</summary>
	public static bool IsWorn( string source ) => source.StartsWith( "parts/", StringComparison.OrdinalIgnoreCase ) && Kinds.Any( x => source.AsSpan( 6 ).StartsWith( $"{x}_", StringComparison.OrdinalIgnoreCase ) );

	protected override object Load()
	{
		var builder = Model.Builder.WithName( Path );
		using var data = Host.OpenArchive( file );
		if ( GameMount.ReadModel( data ) is not { } model ) return builder.Create();

		using var archive = Host.OpenArchive( CharacterLoader.AnimationsOf( Human ) );
		var (skeleton, _) = CharacterRig.ReadFiles( archive );
		var bones = CharacterRig.MapBones( skeleton, model );
		CharacterRig.AddBones( builder, skeleton, model, bones );
		ModelMeshes.Add( builder, model, new MaterialLibrary( Host, Path, textureFolders ), model.Meshes.Select( x => x.Vertices.Select( y => ModelMeshes.Convert( y, bones ) ).ToArray() ).ToArray() );
		return builder.Create().KeepMaterials();
	}
}
