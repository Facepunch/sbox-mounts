using IdTech3.Formats;

namespace IdTech3;

sealed class MdmModelLoader( GameData game, string path, MdxBank body ) : ResourceLoader<IdTech3Mount>
{
	protected override object Load()
	{
		var data = Mdm.Load( game.Read( path ), body.BindPose, path );
		if ( data is null ) return null;
		var skins = ModelSkins.Find( game, path );
		var skin = skins.Default ?? skins.Others.FirstOrDefault().Map;
		return ModelBuild.Build( Path, data, s => ModelSkins.Material( game, s, skin ), skins.Groups( game ), bones: body.BindBones );
	}
}
