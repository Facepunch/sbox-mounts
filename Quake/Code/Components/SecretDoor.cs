namespace Quake;

[Hide]
public sealed class SecretDoor : Component, Component.IDamageable
{
	[Property] public Train Mover { get; set; }
	[Property] public bool Shootable { get; set; }
	[Property] public string LatchSound { get; set; }
	[Property] public Doo OnOpen { get; set; }

	public void Activate( GameObject user = null )
	{
		if ( !Mover.IsValid() || !Mover.TryStart() ) return;
		if ( LatchSound is not null ) MapAudio.Play( LatchSound, WorldPosition );
		RunDoo( OnOpen, c => c.SetArgument( "user", user ) );
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( Shootable && hit.Damage > 0 ) Activate( hit.Attacker );
	}
}
