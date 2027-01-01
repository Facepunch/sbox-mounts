using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

[Title( "Weapon Animation Cycler" )]
public sealed class WeaponCycler : BaseCombatWeapon
{
	[Property] public SkinnedModelRenderer Pickup { get; set; }
	[Property] public string[] Clips { get; set; } = [];
	SkinnedModelRenderer _view;
	int _sequence;

	internal static GameObject Create( HalfLifeGameMount mount, Entity entity )
	{
		if ( entity.GetString( "model" ) is not { Length: > 0 } name || mount.FindMountPath( name ) is not {} file ) return null;
		var path = $"mount://{mount.Ident}/{file}.vmdl";
		if ( Model.Load( path ) is not { IsError: false } model || mount.GetByPath( path ) is not ModelLoader loader ) return null;

		var go = MapBuilder.CreatePoint( entity );
		go.NetworkMode = NetworkMode.Object;
		var pickup = go.AddComponent<SkinnedModelRenderer>();
		pickup.Model = model;
		pickup.UseAnimGraph = false;
		MapBuilder.ApplyBody( pickup, entity );
		var hull = go.AddComponent<BoxCollider>();
		hull.Static = true;
		hull.Center = Vector3.Up * 8;
		hull.Scale = new Vector3( 32, 32, 16 );
		var weapon = go.AddComponent<WeaponCycler>();
		weapon.Pickup = pickup;
		weapon.Clips = loader.Sequences.Take( 8 ).Select( s => s.Description.NumFrames > 1 && s.Description.Fps == 0 ? null : s.Name ).ToArray();
		weapon.DisplayName = "Weapon Animation Cycler";
		weapon.UsesAmmo = weapon.UsesClips = false;
		weapon.DeployTime = 1;
		weapon.PrimaryDelay = weapon.SecondaryDelay = 0.3f;
		weapon.SecondaryAutomatic = true;
		return go;
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		GetComponent<Relay>()?.Trigger( inventory.GameObject );
	}

	protected override void CreateViewModel()
	{
		if ( IsProxy || Holder is not PlayerController || ViewModel.IsValid() || !Pickup.IsValid() ) return;
		ViewModel = new GameObject( GameObject, false, DisplayName );
		ViewModel.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		ViewModel.Tags.Add( "firstperson", "viewmodel" );
		_view = ViewModel.AddComponent<SkinnedModelRenderer>();
		_view.Model = Pickup.Model;
		_view.UseAnimGraph = false;
		_view.RenderOptions.Game = false;
		_view.RenderOptions.Overlay = true;
		ViewModel.Enabled = true;
		Play( 0 );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Pickup.IsValid() ) Pickup.Enabled = !IsHeld;
		if ( ViewModel.IsValid() && Scene.Camera.IsValid() ) ViewModel.WorldTransform = Scene.Camera.WorldTransform;
	}

	public override void PrimaryAttack() => Play( _sequence );

	public override void SecondaryAttack()
	{
		var next = (_sequence + 1) % 8;
		_sequence = next < Clips.Length && Clips[next] is not null ? next : 0;
		Play( _sequence );
	}

	void Play( int sequence )
	{
		if ( !_view.IsValid() || sequence >= Clips.Length || Clips[sequence] is not {} clip ) return;
		_view.Sequence.Name = clip;
		_view.Sequence.Time = 0;
	}
}
