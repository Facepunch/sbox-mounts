namespace Doom;

public sealed class BfgSpray : Component
{
	[Property] public float Range { get; set; }
	[Property] public string FlashPath { get; set; }
	internal void Fire( GameObject shooter )
	{
		if ( !shooter.IsValid() ) return;
		var origin = shooter.GetComponent<PlayerController>() is { } player ? player.EyePosition : shooter.WorldPosition;
		HashSet<GameObject> flashed = [];
		for ( int i = 0; i < 40; i++ )
		{
			var direction = Rotation.FromYaw( -45 + i * 2.25f ) * WorldRotation.Forward;
			var hit = Scene.Trace.Ray( origin, origin + direction * Range ).IgnoreGameObjectHierarchy( shooter ).WithoutTags( "trigger" ).Run();
			if ( !hit.Hit || !hit.GameObject.IsValid() || hit.GameObject.GetComponentInParent<IDamageable>() is not { } target ) continue;
			int damage = 0;
			for ( int roll = 0; roll < 15; roll++ ) damage += Game.Random.Int( 1, 8 );
			if ( flashed.Add( hit.GameObject ) && FlashPath is not null && GameObject.GetPrefab( FlashPath ) is { } prefab )
			{
				var flash = prefab.Clone( hit.HitPosition );
				if ( Networking.IsActive ) flash.NetworkSpawn();
			}
			target.OnDamage( new DamageInfo { Attacker = shooter, Weapon = GameObject, Origin = origin, Position = hit.HitPosition, Damage = damage } );
		}
	}
}
