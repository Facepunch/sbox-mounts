namespace IdTech3.jedi;

public enum JediNpcDisposition
{
	Hostile, Friendly, Neutral
}

/// <summary>Validated recipe shared by the creator and host-side NPC placement.</summary>
public sealed record JediNpcTemplate
{
	public Guid Id { get; init; } = Guid.NewGuid();
	public string Name { get; init; } = "Stormtrooper";
	public string ProfileId
	{
		get; init;
	}
	public int Skill { get; init; } = 3;
	public JediWeaponId Weapon { get; init; } = JediWeaponId.Blaster;
	public JediNpcDisposition Disposition { get; init; } = JediNpcDisposition.Hostile;
	public JediSaberColor? SaberColor
	{
		get; init;
	}
	public bool ForceEnabled => false;

	public void Validate( IReadOnlyCollection<JediBotProfile> profiles )
	{
		if ( Id == Guid.Empty || string.IsNullOrWhiteSpace( Name ) || Name.Length > 64 || Name.Any( char.IsControl ) )
			throw new InvalidDataException( "Name must contain 1–64 characters." );
		if ( !profiles.Any( p => p.Id == ProfileId ) )
			throw new InvalidDataException( "Unknown multiplayer bot profile." );
		if ( Skill is < 1 or > 5 || !Enum.IsDefined( Disposition ) || !AllowedWeapons.Contains( Weapon ) || (SaberColor.HasValue && !Enum.IsDefined( SaberColor.Value )) )
			throw new InvalidDataException( "Invalid NPC settings." );
	}
	[SkipHotload]
	public static readonly JediWeaponId[] AllowedWeapons = [JediWeaponId.Saber, JediWeaponId.BlasterPistol, JediWeaponId.Blaster, JediWeaponId.Disruptor, JediWeaponId.Bowcaster, JediWeaponId.Repeater, JediWeaponId.Demp2, JediWeaponId.Flechette, JediWeaponId.RocketLauncher, JediWeaponId.Concussion, JediWeaponId.Bryar];
}
