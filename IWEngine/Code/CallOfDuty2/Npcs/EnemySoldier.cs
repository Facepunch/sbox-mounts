namespace IWEngine.CallOfDuty2;

/// <summary>A soldier who fights by himself. He takes part in matches too, in place of players who aren't there.</summary>
[Title( "Call of Duty 2 Soldier" ), Category( "Call of Duty 2" ), Icon( "military_tech" )]
public sealed class EnemySoldier : BotSoldier
{
	static GameMount Mount => IWMount.Of( GameMount.Id ) as GameMount;
	internal GunKind Gun => Mount?.GetGun( GunName );
	internal SoldierKind Who => Mount?.Soldiers.FirstOrDefault( x => x.Id == Look );
	internal override IWMount Host => Mount;
	internal override IGunInfo Info => Gun;
	internal override ISoldier Self => Who;
	private protected override string HeadTag => GunHit.HeadTag;
	private protected override string MeleeTag => GunHit.MeleeTag;
	private protected override void Prepare() => GunHit.Prepare( Gun );
	private protected override IEnumerable<(Vector3, GameObject)> Dangers() => Scene.GetAllComponents<Grenade>().Where( x => x.IsLive ).Select( x => (x.WorldPosition, x.Attacker) );
	private protected override void Throw( IGunInfo grenade, Vector3 from, Vector3 velocity ) => Grenade.Throw( Scene, (GunKind)grenade, GameObject, from, velocity );
	private protected override void Launch( Ray ray ) => GunProjectile.Launch( Gun, GameObject, GameObject, ray.Position, ray.Forward );

	private protected override string ShotSound( bool last ) => last && Gun.Weapon["lastShotSound"] is { } end ? end : Gun.Weapon["fireSound"];
	private protected override string ReloadSound( bool empty ) => (Gun.Weapon.Segmented ? Gun.Weapon["reloadStartSound"] : empty ? Gun.Weapon["reloadEmptySound"] : null) ?? Gun.Weapon["reloadSound"];
	private protected override string SwingSound( bool hits ) => hits ? "melee_hit" : "melee_swing_large";
	private protected override string LineOf( string what, string nation ) => Mount.Sounds.LineOf( what, nation, GameObject.Id.GetHashCode() );
	private protected override void HearStep( bool walks, float speed, string ground ) => Mount.Sounds?.PlayOn( walks ? "step_walk" : "step_run", ground, WorldPosition );

	private protected override GunTracer NextTracer() => GunHit.Tracer;
	private protected override void Whizz( Vector3 from, Vector3 to ) => GunHit.Whizz( Scene, null, from, to );
	private protected override void Land( GameObject target, Surface surface, Vector3 at, Vector3 normal, Vector3 way, bool head, bool first ) => GunHit.Land( target, null, at, normal, way, first && Gun.Weapon.IsRifle );

	private protected override (int, int) CountGrenades() => GunKind.GrenadesWith( GunName );
	private protected override IGunInfo GrenadeOf( bool frag ) => Who is not { } who ? null : Mount?.GetGun( frag ? GunKind.GrenadeOf( who.Nation ) : GunKind.SmokeOf( who.Nation ) );

	private protected override IEnumerable<BulletHit> Follow( Ray ray )
	{
		var (gun, hit) = (Gun, BulletTrace( ray.Position, ray.Position + ray.Forward * 10000 ).Run());
		var place = GunHit.PlaceOf( hit.Hitbox );
		yield return new( hit, gun.Weapon.DamageAt( hit.Distance ) * gun.Weapon.ScaleAt( place ), GunHit.IsHead( place ), hit.Hit ? GunHit.PushOn( hit.GameObject, gun, 4000 ) : 0 );
	}
}
