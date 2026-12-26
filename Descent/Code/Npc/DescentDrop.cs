using System;

namespace Descent;

// descent_spawn.lua, descent_powerups.lua and obj_vj_descent_powerup/init.lua.
// Only robot drops use the drift timer. Menu item placement is owned by Sandbox.
public sealed class DescentDrop : Component
{
	[ConVar( "descent_powerups", ConVarFlags.Saved | ConVarFlags.Replicated )]
	public static bool Drops { get; set; }
	[ConVar( "descent_powerup_gravity", ConVarFlags.Saved | ConVarFlags.Replicated )]
	public static bool Gravity { get; set; }

	internal static bool Supported( int kind ) => kind is 1 or 2 or 10 or 11 or 17 or 18 or 19 or 20 or 21 or 22 or 23;
	internal static float RadiusFor( int kind ) => kind switch { 1 or 11 or 17 or 19 or 21 => 30, 22 => 18, 23 => 20, _ => 25 };
	float _expires, _radius;
	Vector3 _velocity;
	PyroPickup _item;

	internal static void Spawn( int kind, Vector3 origin, Vector3 velocity )
	{
		var go = new GameObject( true, "Descent drop" ) { WorldPosition = origin, NetworkMode = NetworkMode.Object };
		go.Tags.Add( "trigger" );
		var item = go.AddComponent<PyroPickup>();
		item.Kind = kind;
		var drop = go.AddComponent<DescentDrop>();
		float Rand() => Game.Random.Float( -0.5f, 0.5f );
		drop._velocity = velocity + new Vector3( Rand(), Rand(), Rand() ) * (velocity.Length + 320);
		if ( Networking.IsActive ) go.NetworkSpawn();
	}

	protected override void OnStart()
	{
		_item = GetComponent<PyroPickup>();
		_radius = RadiusFor( _item.Kind );
		_expires = _item.Kind == 23 ? float.PositiveInfinity : Time.Now + Game.Random.Float( 192, 224 ) / (Connection.All.Count > 1 ? 2 : 1);
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || !_item.IsValid() || _item.Taken ) return;
		if ( !Drops || Time.Now >= _expires || GameMount.Current is null ) { GameObject.Destroy(); return; }
		float dt = Math.Clamp( Time.Delta, 0, 0.1f );
		_velocity *= DescentRobot.Damping( 512f / 65536, dt );
		bool falling = Gravity;
		if ( falling ) _velocity += Scene.PhysicsWorld.Gravity * (dt * 0.2f);
		var e = new Vector3( _radius + 3 );
		var wall = Scene.Trace.Box( new BBox( -e, e ), WorldPosition, WorldPosition + _velocity * dt )
			.IgnoreDynamic().IgnoreKeyframed().WithoutTriggers().Run();
		if ( wall.StartedSolid ) { GameObject.Destroy(); return; }
		WorldPosition = wall.EndPosition;
		if ( wall.Hit )
		{
			WorldPosition += wall.Normal * 0.1f;
			_velocity -= wall.Normal * (2 * _velocity.Dot( wall.Normal ));
			if ( falling )
			{
				_velocity *= 0.35f;
				if ( wall.Normal.z > 0.7f && _velocity.Length < 15 ) _velocity = Vector3.Zero;
			}
		}
	}

	internal static bool GiveOnFoot( PlayerController player, int kind )
	{
		if ( player.GetComponent<IDamageable>() is not { Health: > 0 } hp ) return false;
		int boost = 3 * (6 - Math.Clamp( DescentRobot.GlobalDifficulty, 0, 4 ));
		switch ( kind )
		{
			case 1:
				if ( hp.Health >= hp.MaxHealth ) return false;
				hp.Health = MathF.Min( hp.Health + boost, hp.MaxHealth );
				return true;
			case 2:
				if ( hp.Armour >= hp.MaxArmour ) return false;
				hp.Armour = MathF.Min( hp.Armour + boost, hp.MaxArmour );
				return true;
			case 23:
				return DescentCloak.Collect( player.GameObject );
		}
		var (path, amount) = kind switch
		{
			10 or 18 or 20 or 21 => ("ammo/rocket.ammo", 1),
			11 or 19 => ("ammo/rocket.ammo", 4),
			17 => ("ammo/grenade.ammo", 4),
			22 => ("ammo/9mm.ammo", 98),
			_ => (null, 0)
		};
		if ( path is null || player.GetComponent<BaseInventoryComponent>() is not { } inventory ) return false;
		var ammo = GameResource.Load<BaseAmmoResource>( path );
		return ammo is not null && inventory.GiveAmmo( ammo, amount ) > 0;
	}
}

public sealed partial class PyroPickup
{
	protected override void OnFixedUpdate()
	{
		if ( IsProxy || Taken || PyroGX.Data is not { } data || !DescentDrop.Supported( Kind ) ) return;
		if ( !DescentDrop.Drops && GetComponent<DescentDrop>().IsValid() ) return;
		var info = data.Pickup( Kind );
		float radius = CollectionRadius;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.GetComponentInParent<PyroGX>().IsValid() ) continue;
			var near = player.GameObject.GetBounds().ClosestPoint( WorldPosition );
			if ( near.Distance( WorldPosition ) > radius ) continue;
			if ( Scene.Trace.Ray( WorldPosition, near ).IgnoreDynamic().IgnoreKeyframed().WithoutTriggers().Run().Hit ) continue;
			if ( !DescentDrop.GiveOnFoot( player, Kind ) ) continue;
			Taken = true;
			DescentEffects.PlayGameSound( info.Sound, WorldPosition );
			GameObject.Destroy();
			return;
		}
	}
}
