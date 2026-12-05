namespace Source1.Doi;

/// <summary>
/// Dresses a weapon's view model or world model in its default parts. Day of Infamy draws a weapon as its receiver with the magazine,
/// slide, sights, sling and so on as separate models on the same skeleton, so each is bone-merged onto the weapon's own model.
/// </summary>
[Hide]
public sealed class Attachments : Component
{
	readonly List<(SkinnedModelRenderer Part, SkinnedModelRenderer Target)> _parts = [];
	bool _built;

	protected override void OnUpdate()
	{
		var model = GetComponent<BaseWeaponModel>();
		var target = model?.Renderer;
		if ( !target.IsValid() ) return;

		if ( !_built )
		{
			var mounted = GetComponentInChildren<MountedModel>();
			if ( !mounted.IsValid() || !target.Model.IsValid() || target.Model.IsError || string.IsNullOrEmpty( mounted.ModelPath ) ) return;
			_built = true;
			Build( model, mounted, target );
		}

		// A view model switches its render pass when it starts posing, so each part follows its weapon.
		foreach ( var (part, host) in _parts )
		{
			if ( !part.IsValid() || !host.IsValid() ) continue;
			part.Enabled = host.Enabled;
			part.RenderOptions.Game = host.RenderOptions.Game;
			part.RenderOptions.Overlay = host.RenderOptions.Overlay;
		}
	}

	void Build( BaseWeaponModel model, MountedModel mounted, SkinnedModelRenderer target )
	{
		if ( Sandbox.Mounting.Directory.Get( mounted.MountName ) is not SourceGameMount mount ) return;
		var view = model is ViewModel;
		var data = (view ? mount.FindWeaponScript( mounted.ModelPath, null, null, GetComponent<ViewModel>()?.WeaponClass )
			: mount.FindWeaponScript( null, mounted.ModelPath, null )) as WeaponData;
		foreach ( var path in (view ? data?.ViewAttachments : data?.WorldAttachments) ?? [] )
		{
			var go = new GameObject( target.GameObject, false, System.IO.Path.GetFileNameWithoutExtension( path ) );
			go.NetworkMode = NetworkMode.Never;
			var part = go.AddComponent<SkinnedModelRenderer>();
			part.UseAnimGraph = false;
			part.BoneMergeTarget = target;
			part.RenderType = ModelRenderer.ShadowRenderType.Off;
			part.RenderOptions.Game = target.RenderOptions.Game;
			part.RenderOptions.Overlay = target.RenderOptions.Overlay;
			var attached = go.AddComponent<MountedModel>();
			attached.MountName = mounted.MountName;
			attached.ModelPath = path;
			attached.Renderer = part;
			go.Enabled = true;
			_parts.Add( (part, target) );
		}
	}
}
