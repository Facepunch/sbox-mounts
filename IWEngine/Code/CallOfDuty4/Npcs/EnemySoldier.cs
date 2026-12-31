namespace IWEngine.CallOfDuty4;

/// <summary>A soldier who fights by himself. He takes part in matches too, in place of players who aren't there.</summary>
[Title( "Call of Duty 4 Soldier" ), Category( "Call of Duty 4" ), Icon( "military_tech" )]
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

	bool Has( string perk ) => Match.IsRunning && Match.Current.Has( Fighter, perk );
	private protected override float SprintsFrom => SoldierMove.SprintsFrom;
	private protected override float SprintScale => SoldierMove.SprintScale;
	private protected override float ReloadScale => Has( Perks.SleightOfHand ) ? Perks.ReloadLess : 1;
	private protected override float ShotScale => Has( Perks.DoubleTap ) ? Perks.ShotLess : 1;
	private protected override bool IsQuiet => Gun?.Weapon.Silenced == true;
	private protected override void Ping() => Match.Ping( GameObject );

	private protected override string ShotSound( bool last ) => last && Gun.Weapon.LastShotSound is { } end ? end : Gun.Weapon.FireSound;
	private protected override string ReloadSound( bool empty ) => (Gun.Weapon.Segmented ? Gun.Weapon.ReloadStartSound : empty ? Gun.Weapon.ReloadEmptySound : null) ?? Gun.Weapon.ReloadSound;
	private protected override string SwingSound( bool hits ) => hits ? "melee_knife_stab" : "melee_swing_small";
	private protected override string LineOf( string what, string nation ) => Mount.Sounds.LineOf( what, nation );
	private protected override void HearStep( bool walks, float speed, string ground ) => Mount.Sounds?.PlayOn( walks ? "step_walk" : speed > SprintsFrom ? "step_sprint" : "step_run", ground, WorldPosition, Has( Perks.DeadSilence ) ? Perks.QuietSteps : 1 );

	int _bullets;
	private protected override GunTracer NextTracer() => Gun.Tracer is { } look && _bullets++ % Math.Max( 1, look.Every ) == 0 ? look : null;
	private protected override void Whizz( Vector3 from, Vector3 to ) => GunHit.Whizz( Scene, from, to );
	private protected override void Land( GameObject target, Surface surface, Vector3 at, Vector3 normal, Vector3 way, bool head, bool first ) => GunHit.Land( Scene, Gun, target, surface, at, normal, way, head );

	private protected override (int, int) CountGrenades() => (Has( Perks.Frags ) ? 3 : 1, Has( Perks.Specials ) ? 3 : 1);
	private protected override IGunInfo GrenadeOf( bool frag ) => Mount?.GetGun( frag ? GunKind.Frag : GunKind.SpecialWith( Gun ) );
	private protected override string ThrowLine( IGunInfo grenade ) => ((GunKind)grenade).Weapon switch { { IsSmoke: true } => "smokeattack", { IsFlash: true } => "flashattack", { IsStun: true } => "stunattack", _ => "grenadeattack" };

	private protected override IEnumerable<BulletHit> Follow( Ray ray )
	{
		var gun = Gun;
		foreach ( var (hit, power, far) in Piercing.Follow( Mount, gun, Has( Perks.DeepImpact ), ray, 10000, BulletTrace ) )
		{
			int place = GunHit.LocationOf( hit.Hitbox );
			yield return new( hit, gun.Weapon.DamageAt( far ) * GunHit.ScaleAt( gun.Weapon, place ) * power, GunHit.IsHead( place ), hit.Hit ? GunHit.PushOn( hit.GameObject, gun, 4000 ) : 0 );
		}
	}
}
