using Sandbox;
using Sandbox.UI;
using System.Linq;

namespace SourceEngine2.CounterStrike2;

public sealed class Flashbang : Component
{
	TimeUntil expires;
	Panel flash;

	internal static void Blind( Scene scene, Vector3 position )
	{
		if ( !scene.Camera.IsValid() ) return;
		var viewer = scene.GetAll<PlayerController>().FirstOrDefault( p => p.Active && !p.IsProxy && p.UseCameraControls );
		var eye = viewer?.EyeTransform ?? scene.Camera.WorldTransform;
		position += Vector3.Up;
		var delta = position - eye.Position;
		var distance = delta.Length;
		if ( distance >= 3000 ) return;
		var trace = scene.Trace.Ray( position, eye.Position ).WithoutTags( "trigger", "playerclip" );
		if ( viewer.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( viewer.GameObject );
		if ( trace.Run().Hit ) return;

		// CS2 uses four eye-direction bands, each with linear distance falloff.
		var exposure = eye.Forward.Dot( delta.Normal ) switch
		{
			>= 0.6f => 2.5f,
			>= 0.3f => 1.75f,
			>= -0.2f => 1,
			_ => 0.5f
		};
		var duration = 3 * (1 - distance / 3000) * exposure / 1.4f;
		var effect = scene.GetAll<Flashbang>().FirstOrDefault();
		if ( !effect.IsValid() )
		{
			var go = new GameObject( false, "Flashbang" ) { NetworkMode = NetworkMode.Never };
			go.AddComponent<ScreenPanel>().ZIndex = 10000;
			effect = go.AddComponent<Flashbang>();
			go.Enabled = true;
		}
		if ( effect.expires > duration ) return;
		effect.expires = duration;
	}

	protected override void OnStart()
	{
		flash = new Panel( GetComponent<ScreenPanel>().GetPanel() );
		flash.Style.Width = flash.Style.Height = Length.Percent( 100 );
		flash.Style.PointerEvents = PointerEvents.None;
		flash.Style.BackgroundColor = Color.White;
	}

	protected override void OnUpdate()
	{
		if ( expires <= 0 ) { GameObject.Destroy(); return; }
		float fade = ((float)expires / 3).Clamp( 0, 1 );
		flash.Style.Opacity = fade * fade;
	}
}
