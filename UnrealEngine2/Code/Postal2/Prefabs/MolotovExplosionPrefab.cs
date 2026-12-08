using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class MolotovExplosionPrefab( float damage, float radius, string sound, string glass, string pillar, string ball, float ballHeight,
	string groundFire )
	: ExplosionPrefab( 0, damage, radius, 0, [], [], [], sound, null )
{
	protected override void Configure( GameObject root )
	{
		var fire = root.AddComponent<MolotovFireColumn>();
		if ( glass is not null ) fire.Glass = GameObject.GetPrefab( $"mount://{Host.Ident}/{glass}" );
		fire.Pillar = GameObject.GetPrefab( $"mount://{Host.Ident}/{pillar}" );
		fire.Ball = GameObject.GetPrefab( $"mount://{Host.Ident}/{ball}" );
		fire.BallHeight = ballHeight;
		fire.GroundFire = GameObject.GetPrefab( $"mount://{Host.Ident}/{groundFire}" );
	}
}
