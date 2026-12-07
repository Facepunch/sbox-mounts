using Sandbox;
using Sandbox.Mounting;
using System.Linq;
using System.Threading.Tasks;

namespace UnrealEngine2.KillingFloor;

/// <summary>
/// Killing Floor (2009, Tripwire Interactive), Steam app 1250. UE2.5 packages (version 128, licensee 29).
/// Registers the raw package content through the shared <see cref="Base.GameMount"/> code, then the
/// gameplay prefabs (weapons, Zeds and survivors) that are built from the game's own UnrealScript defaults.
/// </summary>
public sealed partial class GameMount : Base.GameMount
{
	public override string Ident => "killingfloor";
	public override string Title => "Killing Floor";
	public override long? SteamAppId => 1250;
	protected override float UnitsToInches => Units.InchesPerUnit;
	// KF's characters drop to their low-detail meshes very close at modern resolutions; keep full detail three times as far.
	protected override float LodDistanceScale => 3;
	// Bake the stock-material workaround into the models too, so spawn-menu thumbnails aren't washed out or see-through.
	protected internal override Sandbox.Material ModelMaterial( Sandbox.Material material ) => Components.KfStockMaterials.Convert( material ) ?? material;
	protected internal override string ModelMaterialSuffix => Components.KfStockMaterials.Suffix;

	// KF layers hit reactions and fire animations from the second spine bone up (AnimBlendParams(1, ..., 'CHR_Spine2')).
	/// <summary>KF's <c>SpineBone1</c>: hit reactions play from here up (<c>KFMonster.DoAnimAction</c>).</summary>
	internal const string UpperBodyMask = "upper_body";
	/// <summary>
	/// KF's <c>FireRootBone</c>: the Scrake's and Fleshpound's melee plays from here up, so they swing while walking
	/// (their <c>DoAnimAction</c>).
	/// </summary>
	internal const string AttackMask = "attack_body";

	/// <summary>
	/// The bone masks KF's layered animation uses, by mask name, each with the bone it starts from: the mask covers that
	/// bone and everything below it (<see cref="AddBoneMasks"/>).
	/// </summary>
	internal System.Collections.Generic.IReadOnlyDictionary<string, string> BoneMasks { get; } =
		new System.Collections.Generic.Dictionary<string, string> { [UpperBodyMask] = "CHR_Spine2", [AttackMask] = "CHR_Spine1" };

	/// <summary>Adds <see cref="BoneMasks"/> to each skeleton that has their bones, for flinches and attacks layered over locomotion.</summary>
	private protected override void AddBoneMasks( Sandbox.Animation.SkeletonBuilder builder, Model model )
	{
		foreach ( var (mask, bone) in BoneMasks )
			if ( model.Bones.HasBone( bone ) && model.Bones.AllBones.FirstOrDefault() is { } root )
				builder.AddBoneMask( mask, new System.Collections.Generic.Dictionary<string, float> { [root.Name] = 0, [bone] = 1 }, 0 );
	}

	protected override Task Mount( MountContext context )
	{
		foreach ( var (folder, pattern) in new[] { ("Textures", "*.utx"), ("Sounds", "*.uax"), ("Animations", "*.ukx"), ("StaticMeshes", "*.usx") } )
			AddPackages( context, folder, pattern );
		AddMusic( context, "Music" );
		RegisterGameplay( context );
		IsMounted = true;
		return Task.CompletedTask;
	}

	/// <summary>Weapons, NPCs and their supporting resources. Implemented in the other GameMount partials.</summary>
	partial void RegisterGameplay( MountContext context );
}
