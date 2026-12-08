using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record CatSilencer( string ModelPath, string GraphPath, string Skin, string WeaponId, int Shots, string AttachSound, string FireSound )
{
	public string ViewPath => $"entities/parts/{WeaponId}_cat_view.prefab";

	public void Apply( CatWeapon weapon, string mount )
	{
		weapon.CatViewPrefab = GameObject.GetPrefab( $"mount://{mount}/{ViewPath}" );
		weapon.CatPickupPrefab = GameObject.GetPrefab( $"mount://{mount}/entities/items/cat.prefab" );
		weapon.CatCapacity = Shots;
		if ( !string.IsNullOrEmpty( AttachSound ) ) weapon.CatAttachSoundPath = $"mount://{mount}/sounds/{AttachSound}.vsnd";
		if ( weapon is Firearm gun )
		{
			gun.CatProjectilePrefab = GameObject.GetPrefab( $"mount://{mount}/{CatProjectilePrefab.SilencerPath}" );
			if ( !string.IsNullOrEmpty( FireSound ) ) gun.CatFireSoundPath = $"mount://{mount}/sounds/{FireSound}.vsnd";
		}
	}

	public SkinnedModelRenderer Create( GameObject parent, Transform placement, string mount, bool firstPerson )
	{
		var child = new GameObject( parent, firstPerson, "Cat silencer" ) { LocalTransform = placement };
		var renderer = child.AddComponent<SkinnedModelRenderer>();
		renderer.Model = Model.Load( $"mount://{mount}/{ModelPath}" );
		renderer.UseAnimGraph = true;
		renderer.Animation.Graph = Graph.Load( $"mount://{mount}/{GraphPath}" );
		renderer.Materials.SetOverride( 0, Material.Load( $"mount://{mount}/materials/{Skin}.vmat" ) );
		renderer.RenderOptions.Game = !firstPerson;
		renderer.RenderOptions.Overlay = firstPerson;
		return renderer;
	}
}
