namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class WallContact : Component
{
	[Property] public float Damage { get; set; }
	[Property] public RotatingBrush Controller { get; set; }
	[Property] public Collider Field { get; set; }
	private TimeUntil nextDamage;
	private readonly List<Collider> touching = [];

	internal static WallContact Create( GameObject wall, Model model, float damage )
	{
		var hazard = wall.AddComponent<WallContact>();
		hazard.Field = MapBuilder.BrushContactField( wall, model );
		hazard.Damage = damage;
		return hazard;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Field.IsValid() ) return;
		var owner = Controller.IsValid() ? Controller : null;
		if ( (owner?.NextDamage ?? nextDamage) > 0 ) return;
		float amount = Damage != 0 ? Damage : owner?.ContactDamage ?? 0;
		if ( amount <= 0 ) return;
		touching.Clear();
		Field.GetTouching( touching );
		foreach ( var other in touching )
		{
			if ( !other.IsValid() || other.IsTrigger || other.GetComponentInParent<IDamageable>() is not { } target ) continue;
			if ( owner is null ) nextDamage = 0.5f;
			else owner.NextDamage = 0.5f;
			target.OnDamage( new DamageInfo( amount, owner?.GameObject ?? GameObject, GameObject )
				{ Position = other.FindClosestPoint( WorldPosition ), Origin = WorldPosition, Tags = ["crush"] } );
			break;
		}
	}
}
