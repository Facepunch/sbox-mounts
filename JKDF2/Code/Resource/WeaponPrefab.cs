using System;

namespace SithEngine;

public sealed record SithWeaponDef(
	string Id,
	string Title,
	Type WeaponType,
	string PickupModel3do );

public sealed class SithWeaponPrefabLoader( SithWeaponDef def ) : ResourceLoader<SithMount>
{
	private PrefabFile _prefab;

	protected override async Task<object> LoadAsync()
	{
		var modelUrl = Host?.FindModelUrl( def.PickupModel3do );
		if ( string.IsNullOrWhiteSpace( modelUrl ) )
			return null;

		var model = Model.Load( modelUrl );
		if ( model is null || model.IsError )
			return null;

		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", def.Title )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", modelUrl );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, def.Title ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "removable", "nocollide_props", "noclip" );

			var renderer = root.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;

			var typeDesc = Game.TypeLibrary.GetType( def.WeaponType );
			var weapon = (SithWeapon)root.Components.Create( typeDesc );
			weapon.SetupPickup();

			var hull = root.AddComponent<BoxCollider>();
			hull.Scale = model.Bounds.Size;
			hull.Center = model.Bounds.Center;

			var rb = root.AddComponent<Rigidbody>();
			rb.MotionEnabled = false;

			var motion = root.AddComponent<SithPickupMotion>();
			motion.Mode = SithPickupMode.JkPickup;
			motion.FloorClearance = MathF.Max( 4f, -model.Bounds.Mins.z );

			root.AddComponent<SithMagsealProp>();
		}

		return _prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		if ( _prefab is not null )
			PrefabBuilder.Destroy( _prefab );
		_prefab = null;
	}
}
