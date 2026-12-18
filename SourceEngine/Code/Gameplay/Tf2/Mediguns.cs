using System;
using Sandbox.Npcs;

namespace Source1.Tf2;

/// <summary>
/// The Quick-Fix: heals 40% faster and builds ÜberCharge 10% faster, but overheals only to 125%. Its charge is a
/// Megaheal: for 8 seconds healing triples, the Medic heals himself at the same rate, and knockback can't move either
/// of them. When the patient blast-jumps, the Medic is thrown the same way. Values are the TF2 wiki's.
/// </summary>
[Title( "Quick-Fix" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2QuickFix : Tf2Medigun
{
	const string Model = "models/weapons/c_models/c_proto_medigun/c_proto_medigun.mdl";
	public const float HealBonus = 1.4f, MegahealScale = 3, OverhealCap = 1.25f;

	float _selfHeal;

	protected override float HealRateScale => Releasing ? HealBonus * MegahealScale : HealBonus;
	protected override float ChargeRateScale => 1.1f;
	protected override float OverhealLimit => OverhealCap;
	protected override bool ReleaseIsUber => false;
	protected override void ApplyCharge( GameObject target ) => Tf2Status.Add( target, Tf2Cond.Megaheal, 0.5f );
	protected override string MeterLabel => Releasing ? "MEGAHEAL" : base.MeterLabel;

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2QuickFix>( 1, "quickfix", "Quick-Fix", Model, "models/weapons/c_models/c_medic_arms.mdl", w =>
		{
			w.DisplayName = "Quick-Fix";
			w.HoldType = "smg";
			w.UsesAmmo = false;
			w.UsableByNpcs = false;
		}, Tf2CModel.View( "ACT_SECONDARY_VM_", Model ) );

	protected override void HostTick( float dt )
	{
		if ( Releasing && Owner.IsValid() ) Heal( Owner.GameObject, dt, ref _selfHeal );
	}

	/// <summary>
	/// Throws every Medic healing <paramref name="patient"/> with a Quick-Fix the same way the patient's own blast threw them,
	/// on the host.
	/// </summary>
	internal static void Mirror( PlayerController patient, Vector3 velocity )
	{
		if ( !patient.IsValid() ) return;
		foreach ( var gun in patient.Scene.GetAllComponents<Tf2QuickFix>() )
			if ( gun.HealTarget == patient.GameObject && gun.IsActive && gun.Owner.IsValid() && gun.Owner != patient )
				Tf2Blast.Push( gun.Owner, velocity );
	}
}

/// <summary>
/// The Vaccinator. Reload cycles between bullet, blast and fire resistance, and while the beam is on, the Medic and his
/// patient take 10% less of that kind of damage. ÜberCharge builds 67% faster, in four bars; each release spends one
/// bar on a 2.5 second bubble that takes 75% off that kind of damage and stops its crits. Overheal builds 66% slower,
/// and charge builds a third slower on a patient at full health, and slower again once they're nearly fully overhealed.
/// Values are the TF2 wiki's.
/// </summary>
[Title( "Vaccinator" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Vaccinator : Tf2Medigun
{
	const string Model = "models/workshop/weapons/c_models/c_medigun_defense/c_medigun_defense.mdl";
	public const float Bar = 0.25f, ShieldTime = 2.5f, PassiveRefresh = 0.25f;

	[Sync( SyncFlags.FromHost )] public Tf2Resist Resist { get; private set; }

	protected override float ChargeRateScale => 1.67f;
	protected override float OverhealRateScale => 0.34f;
	protected override bool ReleaseIsUber => false;

	protected override float ChargeScaleFor( Component.IDamageable health ) =>
		health.Health >= MathF.Floor( Tf2Conditions.MaxBuffedHealth( health ) * 0.95f ) ? 0.33f
		: health.Health >= health.MaxHealth ? 0.66f : 1;

	protected override string BeamEffect( bool blue ) => $"vaccinator_{(blue ? "blue" : "red")}_beam{(int)Resist + 1}";

	protected override string MeterLabel => $"{Bars}/4";
	protected override string MeterIcon( bool blue ) =>
		$"materials/effects/defense_buff_{Resist switch { Tf2Resist.Bullet => "bullet", Tf2Resist.Blast => "explosion", _ => "fire" }}_{(blue ? "blue" : "red")}";

	/// <summary>Full bars of charge ready to release.</summary>
	public int Bars => (int)MathF.Floor( ChargeLevel / Bar + 0.0001f );

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2Vaccinator>( 1, "vaccinator", "Vaccinator", Model, "models/weapons/c_models/c_medic_arms.mdl", w =>
		{
			w.DisplayName = "Vaccinator";
			w.HoldType = "smg";
			w.UsesAmmo = false;
			w.UsableByNpcs = false;
		}, Tf2CModel.View( "ACT_SECONDARY_VM_", Model ) );

	protected override void Control()
	{
		if ( !Input.Pressed( "reload" ) ) return;
		CycleResist();
		if ( Sounds.Sound( "WeaponMedigun_Vaccinator.Toggle", "tf2" ) is { } sound ) GameObject.PlaySound( sound );
	}

	[Rpc.Host]
	void CycleResist() => Resist = (Tf2Resist)(((int)Resist + 1) % 3);

	/// <summary>Spends a bar on a bubble for the Medic and his patient. A bubble of the same kind can't be stacked.</summary>
	protected override void StartRelease()
	{
		if ( Bars < 1 || !Owner.IsValid() ) return;
		var (_, shield) = Tf2Status.ResistFlags( Resist );
		var targets = new[] { Owner.GameObject, HealTarget }.Where( x => x.IsValid() && !Tf2Status.Has( x, shield ) ).ToList();
		if ( targets.Count == 0 ) return;
		ChargeLevel = MathF.Max( 0, ChargeLevel - Bar );
		foreach ( var target in targets ) Tf2Status.Add( target, shield, ShieldTime, Owner.GameObject, this );
	}

	protected override void HostTick( float dt )
	{
		if ( !HealTarget.IsValid() || !Owner.IsValid() ) return;
		var (passive, _) = Tf2Status.ResistFlags( Resist );
		Tf2Status.Add( Owner.GameObject, passive, PassiveRefresh, Owner.GameObject, this );
		Tf2Status.Add( HealTarget, passive, PassiveRefresh, Owner.GameObject, this );
	}

	protected override void ChargeGained( float before, float after )
	{
		var bars = (int)MathF.Floor( after / Bar + 0.0001f );
		if ( bars > (int)MathF.Floor( before / Bar + 0.0001f ) && bars is >= 1 and <= 4 )
			ChargedSound( $"WeaponMedigun_Vaccinator.Charged_tier_0{bars}" );
	}
}
