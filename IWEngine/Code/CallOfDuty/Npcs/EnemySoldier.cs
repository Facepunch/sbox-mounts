namespace IWEngine.CallOfDuty;

/// <summary>A soldier who fights by himself. He takes part in matches too, in place of players who aren't there.</summary>
[Title( "Call of Duty Soldier" ), Category( "Call of Duty" ), Icon( "military_tech" )]
public sealed partial class EnemySoldier : BotSoldier
{
	static GameMount Mount => IWMount.Of( GameMount.Id ) as GameMount;
	internal GunKind Gun => Mount?.GetGun( GunName );
	internal SoldierKind Who => Mount?.Soldiers.FirstOrDefault( x => x.Id == Look );

	internal override IWMount Host => Mount;
	internal override IGunInfo Info => Gun;
	internal override ISoldier Self => Who;
	private protected override string HeadTag => GunHit.HeadTag;
	private protected override string MeleeTag => GunHit.MeleeTag;
	private protected override float AimScale => Gun?.Weapon.IsHeavy == true ? 0.1f : base.AimScale;
	private protected override bool StaysLow => Gun?.Weapon.IsHeavy == true;
	private protected override bool CanLean => true;
	private protected override void Prepare() => GunHit.Prepare( Gun );
	private protected override IEnumerable<(Vector3, GameObject)> Dangers() => Scene.GetAllComponents<Grenade>().Where( x => x.IsLive ).Select( x => (x.WorldPosition, x.Attacker) );
	private protected override void Throw( IGunInfo grenade, Vector3 from, Vector3 velocity ) => Grenade.Throw( Scene, (GunKind)grenade, GameObject, from, velocity );
	private protected override void Launch( Ray ray ) => GunProjectile.Launch( Gun, GameObject, GameObject, ray.Position, ray.Forward );

	private protected override string ShotSound( bool last ) => last && Gun.Weapon["lastShotSound"] is { } end ? end : Gun.Weapon["fireSound"];
	private protected override string ReloadSound( bool empty ) => (Gun.Weapon.Segmented ? Gun.Weapon["reloadStartSound"] : empty ? Gun.Weapon["reloadEmptySound"] : null) ?? Gun.Weapon["reloadSound"];
	private protected override string SwingSound( bool hits ) => hits ? "melee_hit" : "melee_swing_large";
	private protected override string LineOf( string what, string nation ) => Mount.Sounds.AnyOf( $"generic_{what}_{nation}_" );
	private protected override void HearStep( bool walks, float speed, string ground ) => Mount.Sounds?.PlayOn( walks ? "step_walk" : "step_run", ground, WorldPosition );

	/// <summary>The noise of a machine gun, which goes on for as long as he shoots.</summary>
	readonly FireLoop _loop = new();
	private protected override void Tend() => _loop.Tend( Mount?.Sounds );
	private protected override void HearShot() => _loop.Shoot( Mount?.Sounds, Gun.Weapon, GameObject );

	private protected override GunTracer NextTracer() => GunHit.Tracer;
	private protected override void Whizz( Vector3 from, Vector3 to ) => GunHit.Whizz( Scene, null, from, to );
	private protected override void Land( GameObject target, Surface surface, Vector3 at, Vector3 normal, Vector3 way, bool head, bool first ) => GunHit.Land( target, null, at, normal, way, Gun.Weapon.IsRifle );

	private protected override (int, int) CountGrenades() => (Match.GrenadesOf( Fighter, GunName ), 0);
	private protected override IGunInfo GrenadeOf( bool frag ) => frag && Who is { } who ? Mount?.GetGun( GunKind.GrenadeOf( who.Nation ) ) : null;

	private protected override IEnumerable<BulletHit> Follow( Ray ray )
	{
		var (gun, hit) = (Gun, BulletTrace( ray.Position, ray.Position + ray.Forward * 10000 ).Run());
		var place = GunHit.PlaceOf( hit.Hitbox );
		yield return new( hit, gun.Weapon.Damage * gun.Weapon.ShareAt( hit.Distance ) * GunHit.ScaleAt( place ), GunHit.IsHead( place ), hit.Hit ? GunHit.PushOn( hit.GameObject, gun, 4000 ) : 0 );
	}
}
