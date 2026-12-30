using GoldSrc.HalfLife;

namespace GoldSrc;

[Hide]
public abstract class PlayerNpc : Npc
{
	internal override float ModelOriginHeight => Definition.Height / 2;
	internal virtual string HeldModel => null;

	internal override void OnModelLoaded( ModelLoader loader )
	{
		Renderer.LocalPosition = Vector3.Up * ModelOriginHeight;
		if ( loader.EyePosition.z > 0 ) EyeHeight = ModelOriginHeight + loader.EyePosition.z;

		if ( HeldModel is null || !MountUtility.TryParse( ModelPath, out var ident ) ||
			Sandbox.Mounting.Directory.Get( ident ) is not GameMount mount ||
			mount.FindFile( $"models/{HeldModel}.mdl" ) is not { } path ) return;

		var model = Model.Load( $"mount://{ident}/{path}.vmdl" );
		if ( model is not { IsError: false } ) return;
		var gun = new GameObject( Renderer.GameObject, false, HeldModel ) { NetworkMode = NetworkMode.Never };
		var renderer = gun.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.BoneMergeTarget = Renderer;
		gun.Enabled = true;
	}
}

[Hide]
public abstract class ArmedPlayerNpc : PlayerNpc
{
	internal abstract string FireSound { get; }
	internal virtual int Pellets => 1;
	internal virtual float Spread => 0;

	internal override void FireBullet( GameObject target, Vector3 origin, Vector3 end )
	{
		TraceBullets( origin, end, Pellets, Definition.Damage, Spread, Definition.Range, tracerFrequency: 0 );
		PlayGunshot( FireSound, origin );
	}
}
