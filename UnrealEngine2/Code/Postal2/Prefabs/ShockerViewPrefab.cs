using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class ShockerViewPrefab( string mesh, string graph, string[] skins, string glow, Vector3 offset ) : Base.WeaponViewPrefab( mesh, graph, skins )
{
	protected override BaseWeaponModel AddWeaponModel( SkinnedModelRenderer model )
	{
		model.CreateBoneObjects = true;
		var hand = model.GetBoneObject( "Bip01 R Hand" );
		if ( !hand.IsValid() ) throw new System.InvalidOperationException( $"Missing Shocker hand on {mesh}." );
		var view = model.GameObject.AddComponent<ShockerView>();
		view.Glow = GameObject.GetPrefab( $"mount://{Host.Ident}/{glow}" ).Clone( new CloneConfig
		{
			Parent = hand, Transform = new Transform( offset.WithY( -offset.y ) * Units.InchesPerUnit ), StartEnabled = false
		} );
		foreach ( var sprite in view.Glow.Components.GetAll<ParticleSpriteRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			sprite.RenderOptions.Game = false;
			sprite.RenderOptions.Overlay = true;
		}
		foreach ( var beam in view.Glow.Components.GetAll<Base.DistanceBeamRenderer>( FindMode.EverythingInSelfAndDescendants ) )
			beam.ViewModel = true;
		return view;
	}
}
