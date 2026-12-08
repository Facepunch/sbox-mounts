using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class GunTarget : MapEntity, Component.IDamageable
{
	[Property] public float Speed { get; set; }
	[Property] public float MaxHealth { get; set; }
	[Property] public bool StartOn { get; set; }
	[Property] public string HitTarget { get; set; }

	public float Health { get; private set; }
	PathNode _node;
	bool _moving, _active;
	TimeUntil _wait;

	internal static GunTarget Create( GameObject brush, Entity entity )
	{
		brush.NetworkMode = NetworkMode.Object;
		var target = brush.AddComponent<GunTarget>();
		target.Speed = entity.GetFloat( "speed" );
		if ( target.Speed == 0 ) target.Speed = 100;
		target.MaxHealth = entity.GetFloat( "health" );
		target.HitTarget = entity.GetString( "message" );
		target.StartOn = (entity.SpawnFlags & 1) != 0;
		return target;
	}

	protected override void OnStart()
	{
		if ( !Networking.IsHost || !Map.IsValid() ) return;
		_node = Map.Find( Target ) as PathNode;
		if ( _node.IsValid() ) WorldPosition = _node.WorldPosition;
		_wait = 0.3f;
	}

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger || !Map.IsValid() ) return;
		StartOn = false;
		_node = Map.Find( Target ) as PathNode;
		_active = _moving = _node.IsValid();
		if ( _active ) Health = MaxHealth;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( StartOn && _wait <= 0 ) Trigger();
		if ( !_active ) return;
		if ( !_moving )
		{
			if ( _wait > 0 ) return;
			_node = Map.IsValid() ? Map.Find( Target ) as PathNode : null;
			_moving = true;
		}
		if ( !_node.IsValid() ) { _active = false; return; }

		var delta = _node.WorldPosition - WorldPosition;
		var step = System.MathF.Abs( Speed ) * Time.Delta;
		if ( delta.Length > step )
		{
			WorldPosition += delta.Normal * step;
			return;
		}

		WorldPosition = _node.WorldPosition;
		Target = _node.Target;
		_wait = _node.Wait < 0 ? float.PositiveInfinity : _node.Wait;
		_moving = false;
		_node.Pass( GameObject );
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || !_active || Health <= 0 || damage.Damage <= 0 ) return;
		Health = System.Math.Max( 0, Health - damage.Damage );
		if ( Health > 0 ) return;
		_active = false;
		if ( Map.IsValid() ) Fire( Map.BuildOutput( HitTarget ), GameObject );
	}
}
