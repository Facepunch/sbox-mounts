namespace Source1.Doi;

/// <summary>What a grenade or rocket does, from the theater's <c>explosives</c> entry its weapon names.</summary>
/// <param name="Model">The model that flies, without the mount prefix.</param>
/// <param name="Fuse">Seconds until a grenade goes off. Zero or less when it goes off on impact instead.</param>
/// <param name="Particle">The particle effect of the blast, or the smoke cloud of a smoke grenade.</param>
/// <param name="Sound">The sound event of the blast.</param>
/// <param name="Bounce">The sound event of it hitting something.</param>
/// <param name="StartSpeed">How fast a rocket leaves the launcher, in units per second.</param>
/// <param name="TopSpeed">How fast it ends up. The same as the start speed when it does not accelerate.</param>
/// <param name="Acceleration">Units per second each second, until it reaches its top speed.</param>
/// <param name="Trail">The particle effect that follows a rocket.</param>
/// <param name="AreaTime">How long what an incendiary leaves behind keeps burning, in seconds. Zero when it leaves nothing.</param>
/// <param name="AreaInterval">Seconds between the burns.</param>
/// <param name="AreaRadius">How far from the blast the burning reaches.</param>
/// <param name="AreaDamage">What each burn does to whatever stands in the area.</param>
public sealed record Explosive( string Model, float Fuse, bool Impact, float Damage, float Radius, string Particle, string Sound, string Bounce,
	float StartSpeed, float TopSpeed, float Acceleration, string Trail, float AreaTime, float AreaInterval, float AreaRadius, float AreaDamage );

/// <summary>A flamethrower's stream, from its entry's <c>flamethrower</c> block.</summary>
/// <param name="Range">How far a puff of flame carries, in units.</param>
/// <param name="Close">Damage per second to what is close to the nozzle.</param>
/// <param name="Far">Damage per second to what is further out.</param>
/// <param name="Particle">The flame at the nozzle, as seen by the wielder.</param>
/// <param name="WorldParticle">The flame at the nozzle, as seen by everyone else.</param>
public sealed record FlameStream( float Range, float Close, float Far, string Particle, string WorldParticle );

/// <summary>How a weapon is aimed down its sights.</summary>
/// <param name="Pose">The viewmodel's delta sequence that carries the gun to the eye. Some sights have their own.</param>
/// <param name="InTime">Seconds to bring the sights up.</param>
/// <param name="OutTime">Seconds to lower them.</param>
/// <param name="FovOffset">Degrees the view narrows by, from Day of Infamy's 90. Negative.</param>
/// <param name="ViewModelFov">The viewmodel's lens while aimed, if it changes.</param>
public sealed record AimData( string Pose, float InTime, float OutTime, float FovOffset, float? ViewModelFov );

/// <summary>A weapon's theater entry, with what the base weapon data has no place for.</summary>
public sealed class WeaponData : SourceModelWeaponData
{
	/// <summary>What a grenade weapon throws or a launcher fires.</summary>
	public Explosive Payload { get; set; }

	/// <summary>
	/// The family of third-person animations a soldier plays holding the weapon. A soldier model names them by it,
	/// as in <c>ACT_STAND_IDLE_RIFLE_CLIP</c> for <c>rifle_clip</c>.
	/// </summary>
	public string ActTable { get; set; }

	/// <summary>
	/// The parts a weapon wears when nothing is attached to it: its magazine, slide, sights, sling and the like. A weapon's own model is
	/// the receiver alone, and these are models on the same skeleton, drawn over it. Paths without the mount prefix.
	/// </summary>
	public string[] ViewAttachments { get; set; } = [];

	/// <summary>The same parts for the weapon as others see it.</summary>
	public string[] WorldAttachments { get; set; } = [];

	/// <summary>How the weapon is aimed, or null for one the theater gives no "ironsight" ability.</summary>
	public AimData Aim { get; set; }

	/// <summary>Holds one more round in its chamber than its magazine or tube does.</summary>
	public bool Chambers { get; set; }

	/// <summary>Ends every reload with the extra round, even one from empty, as a pump shotgun that is loaded round by round does.</summary>
	public bool ChambersFromEmpty { get; set; }

	/// <summary>The casing its ammo leaves behind. A path without the mount prefix.</summary>
	public string ShellModel { get; set; }

	/// <summary>Whether its theater entry lists both semi-automatic and full-automatic fire, which the holder switches between.</summary>
	public bool SelectsFire { get; set; }

	/// <summary>Seconds between shots on a weapon's slower automatic setting, the BAR's. Null when it has only the one rate.</summary>
	public float? SlowCycleTime { get; set; }

	/// <summary>The stream of a flamethrower.</summary>
	public FlameStream Flame { get; set; }

	/// <summary>Seconds one melee swing takes from start to recovery.</summary>
	public float SwingDuration { get; set; }
}
