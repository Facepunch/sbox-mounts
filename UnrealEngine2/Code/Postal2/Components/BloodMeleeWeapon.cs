using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public class BloodMeleeWeapon : MeleeWeapon
{
	[Property] public Material[] BloodSkins { get; set; }
	[Property] public int ViewBloodSlot { get; set; }
	[Property] public int WorldBloodSlot { get; set; }
	[Sync, Change( nameof( OnBloodChanged ) )] public int BloodStage { get; internal set; }

	protected virtual int BloodStages => BloodSkins.Length;

	protected override void Hit( SceneTraceResult hit )
	{
		AdvanceBloodStage( hit );
		base.Hit( hit );
	}

	protected void AdvanceBloodStage( SceneTraceResult hit )
	{
		if ( BloodStage < BloodStages && AdvancesBloodStage( hit ) ) BloodStage++;
	}

	protected virtual bool AdvancesBloodStage( SceneTraceResult hit ) => IsFlesh( hit.Surface );

	void OnBloodChanged( int previous, int stage )
	{
		if ( stage <= 0 || stage > BloodStages ) return;
		ApplyBloodStage( stage );
	}

	protected virtual void ApplyBloodStage( int stage )
	{
		ApplySkin( ViewModel, ViewBloodSlot, BloodSkins[stage - 1] );
		ApplySkin( WorldModel, WorldBloodSlot, BloodSkins[stage - 1] );
	}

	protected static void ApplySkin( GameObject model, int slot, Material skin )
	{
		if ( slot >= 0 && model.IsValid() && model.GetComponentInChildren<ModelRenderer>() is { } renderer )
			renderer.Materials.SetOverride( slot, skin );
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		OnBloodChanged( 0, BloodStage );
	}

	protected override void OnHolstered()
	{
		if ( !IsProxy ) BloodStage = 0;
		base.OnHolstered();
	}
}
