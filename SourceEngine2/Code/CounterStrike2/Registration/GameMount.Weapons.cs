using Sandbox.Mounting;
using SourceEngine2.Base;

namespace SourceEngine2.CounterStrike2;

sealed partial class GameMount
{
	protected override void RegisterResources( MountContext context, Content source )
	{
		var library = new WeaponLibrary( source );
		context.Add( ResourceType.GameResource, BulletSurfaces.File, new BulletSurfaces.Loader( source ) );
		context.Add( ResourceType.Binary, DecalGroups.File, new DecalGroups( source ) );
		context.Add( ResourceType.Binary, WeaponLibrary.SoundBank, new WeaponSoundBank( source, library.Sounds ) );

		// Only register names here. The first requested weapon opens the shared vdata.
		foreach ( var name in WeaponNames )
		{
			var loader = new WeaponPrefab( library );
			loader.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, $"entities/weapons/{name}.prefab", loader );
		}
	}

	static readonly string[] WeaponNames =
	[
		"glock", "hkp2000", "usp_silencer", "p250", "elite", "fiveseven", "tec9", "cz75a", "deagle", "revolver",
		"mac10", "mp9", "mp7", "mp5sd", "ump45", "p90", "bizon",
		"galilar", "famas", "ak47", "m4a1", "m4a1_silencer", "aug", "sg556", "ssg08", "awp", "g3sg1", "scar20",
		"nova", "xm1014", "mag7", "sawedoff", "m249", "negev", "taser",
		"hegrenade", "flashbang", "smokegrenade", "decoy", "molotov", "incgrenade", "c4", "healthshot",
		"knife", "knife_t", "bayonet", "knife_css", "knife_flip", "knife_gut", "knife_karambit", "knife_m9_bayonet",
		"knife_tactical", "knife_falchion", "knife_survival_bowie", "knife_butterfly", "knife_push", "knife_cord",
		"knife_canis", "knife_ursus", "knife_gypsy_jackknife", "knife_outdoor", "knife_stiletto", "knife_widowmaker",
		"knife_twinblade", "knife_skeleton", "knife_kukri"
	];
}
