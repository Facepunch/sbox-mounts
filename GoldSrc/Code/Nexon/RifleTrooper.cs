namespace GoldSrc.Nexon;

public sealed class RifleTrooper : StudioMonster
{
	internal override Vector3 AttackOrigin => Renderer.WorldPosition;

	internal override void FireBullet( GameObject target, Vector3 origin, Vector3 end )
	{
		var aim = Rotation.LookAt( end - origin );
		var direction = aim.Forward + aim.Right * Game.Random.Float( -0.05f, 0.05f ) + aim.Up * Game.Random.Float( -0.05f, 0.05f );
		TraceBullet( origin, direction, Definition.Damage, Definition.Range, tracerFrequency: 1 );
		PlayGunshot( Sounds.Attack, origin, volume: 0.4f );
	}
}
