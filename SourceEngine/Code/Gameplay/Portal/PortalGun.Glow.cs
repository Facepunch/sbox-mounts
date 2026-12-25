using System;

namespace Source1.Portals;

public sealed partial class PortalGun
{
	[Sync( SyncFlags.FromHost )] int LastFired { get; set; }

	readonly GunGlow _viewGlow = new();
	readonly GunGlow _worldGlow = new();

	void UpdateGlow()
	{
		// The tube remembers
		// the last shot even when it failed to place a portal.
		Color color = LastFired switch
		{
			1 => new Color32( 64, 160, 255 ),
			2 => new Color32( 255, 160, 32 ),
			_ => new Color32( 128, 128, 128 )
		};
		var pulse = MathF.Abs( Time.Now % 2 - 1 );
		_viewGlow.Update( ViewModel, MountName, color, pulse, true );
		_worldGlow.Update( WorldModel, MountName, color, pulse, false );
	}

	sealed class GunGlow
	{
		GameObject _model;
		readonly List<SpriteRenderer> _tube = [];
		readonly List<SpriteRenderer> _arms = [];
		SpriteRenderer _muzzle;

		public void Update( GameObject model, string mount, Color color, float pulse, bool firstPerson )
		{
			if ( !model.IsValid() ) return;
			if ( model != _model )
			{
				var renderer = model.GetComponentInChildren<SkinnedModelRenderer>();
				if ( !renderer.IsValid() || !renderer.GetAttachmentObject( "Inside_effects" ).IsValid() ) return;
				_model = model;
				_tube.Clear();
				_arms.Clear();
				SpriteRenderer Add( string name, string sprite ) => renderer.GetAttachmentObject( name ) is { } point
					? MountedEffects.AddSprite( point, sprite, mount ) : null;

				_muzzle = Add( "Inside_effects", "sprites/portalgun_effects" );
				for ( int i = 1; i <= 5; i++ )
					if ( Add( $"Beam_point{i}", "sprites/portalgun_effects" ) is { } beam )
					{
						beam.Size = 0.04f * 128;
						_tube.Add( beam );
					}
				for ( int arm = 1; arm <= 3; arm++ )
					for ( int point = 1; point <= 2; point++ )
						if ( Add( $"Arm{arm}_attach{point}", "sprites/glow04_noz" ) is { } glow ) _arms.Add( glow );
			}

			var tint = (color * ((96 + 32 * pulse) / 255f)).WithAlpha( 1 );
			if ( _muzzle.IsValid() )
			{
				_muzzle.Size = 3 + pulse;
				_muzzle.Color = tint;
			}
			foreach ( var beam in _tube ) beam.Color = tint;
			foreach ( var glow in _arms )
			{
				var width = Game.Random.Float( 0.0075f, 0.05f ) * (firstPerson ? 128 : 256);
				glow.Size = float.Lerp( glow.Size.x, width, Math.Min( 1, Time.Delta / 0.1f ) );
				glow.Color = (new Color( 1, 128 / 255f, 0 ) * Game.Random.Float( 10 / 255f, 24 / 255f )).WithAlpha( 1 );
			}
		}
	}
}
