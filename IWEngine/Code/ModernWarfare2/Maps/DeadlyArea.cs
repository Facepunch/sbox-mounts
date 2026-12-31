namespace IWEngine.ModernWarfare2;

/// <summary>A part of the level that hurts those in it, however it's cut.</summary>
/// <param name="Corners">Where its box is, and <paramref name="Sides"/> what cuts that down.</param>
public sealed record AreaBlock( BBox Corners, Plane[] Sides )
{
	/// <summary>Whether a place is behind all of the block's sides.</summary>
	public bool Holds( Vector3 at ) => Corners.Contains( at ) && Sides.All( x => x.GetDistance( at ) <= 0 );
}

/// <summary>Hurts whoever gets there, such as those who fall off a roof that they weren't meant to.</summary>
[Hide]
public sealed class DeadlyArea : Component
{
	const float Often = 0.5f, Above = 8;

	internal (AreaBlock[] Blocks, float Damage)[] Areas { get; set; } = [];
	TimeUntil _next;

	protected override void OnFixedUpdate()
	{
		if ( !_next || !Networking.IsHost ) return;
		_next = Often;
		foreach ( var body in Scene.GetAllComponents<IDamageable>().OfType<Component>().Where( x => x.IsValid() ).ToArray() )
		{
			var at = body.WorldPosition + Vector3.Up * Above;
			foreach ( var (blocks, damage) in Areas )
				if ( body.IsValid() && blocks.Any( x => x.Holds( at ) ) ) (body as IDamageable).OnDamage( new DamageInfo { Damage = damage, Position = at, Origin = at } );
		}
	}
}
