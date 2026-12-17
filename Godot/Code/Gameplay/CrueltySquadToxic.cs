using System;

namespace CrueltySquad;

/// <summary>
/// The player's toxic state (Player.gd's set_toxic(), from a fleshrat's bite). Every 40th physics tick (30 a second)
/// it does 20 damage, which the player takes a quarter of (5), and after the ninth it clears; another bite meanwhile
/// changes nothing. While it lasts the view drifts (the look's pitch gains sin(t × 0.1) × 0.01 and its yaw cos(t × 0.08)
/// × 0.01 radians a tick), the walk is 7 + sin(t) m/s against the usual 9, and "TOXIC CRISIS / FLUSHING BIOLOGICAL
/// SYSTEMS" flickers on every other frame (UI.gd's Toxic_UI).
/// </summary>
public sealed partial class CrueltySquadToxic : Component
{
	const float Tick = 1 / 30f;

	int _time;
	int _doses;
	float _tickTime;
	int _frame;
	PlayerController _controller;
	float _walk, _run;

	/// <summary>set_toxic() on whatever <paramref name="victim"/> is part of, if it's a player.</summary>
	public static void Poison( GameObject victim )
	{
		if ( !victim.IsValid() )
			return;
		var root = victim.Root;
		var controller = root.Components.Get<PlayerController>( FindMode.EverythingInSelfAndDescendants );
		if ( !controller.IsValid() )
			return;
		if ( root.Components.Get<CrueltySquadToxic>() is { } existing && existing.IsValid() )
			return;
		var toxic = root.AddComponent<CrueltySquadToxic>();
		toxic.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
		toxic._controller = controller;
	}

	protected override void OnStart()
	{
		if ( _controller.IsValid() )
		{
			_walk = _controller.WalkSpeed;
			_run = _controller.RunSpeed;
		}
	}

	protected override void OnDestroy()
	{
		if ( _controller.IsValid() && _walk > 0 )
		{
			_controller.WalkSpeed = _walk;
			_controller.RunSpeed = _run;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !_controller.IsValid() )
		{
			Destroy();
			return;
		}

		_tickTime += Time.Delta;
		while ( _tickTime >= Tick )
		{
			_tickTime -= Tick;
			_time++;

			if ( !IsProxy )
			{
				// rotation_helper.rotation.x += sin(time_2 × 0.1) × 0.01; rotation.y += cos(time_2 × 0.08) × 0.01
				var eye = _controller.EyeAngles;
				eye.pitch += (MathF.Sin( _time * 0.1f ) * 0.01f).RadianToDegree();
				eye.yaw += (MathF.Cos( _time * 0.08f ) * 0.01f).RadianToDegree();
				_controller.EyeAngles = eye;
			}

			// move_speed = 7 + sin(time_2), against base_move_speed 9.
			if ( _walk > 0 )
			{
				var scale = (7 + MathF.Sin( _time )) / 9;
				_controller.WalkSpeed = _walk * scale;
				_controller.RunSpeed = _run * scale;
			}

			if ( _time % 40 == 0 )
			{
				// damage(20) to the player, who takes a quarter of it outside punishment mode.
				var at = _controller.WorldPosition;
				_controller.GameObject.Root.Components.Get<Component.IDamageable>( FindMode.EverythingInSelfAndDescendants )
					?.OnDamage( new DamageInfo { Damage = 20 * 0.25f, Position = at, Origin = at } );
				if ( ++_doses >= 9 )
				{
					Destroy();
					return;
				}
			}
		}
	}

	protected override void OnUpdate()
	{
		if ( IsProxy || !_controller.IsValid() )
			return;
		var camera = Scene.Camera;
		if ( !camera.IsValid() )
			return;

		// Toxic_UI.visible = not Toxic_UI.visible, every other frame: on one frame in two (four frames a cycle).
		_frame++;
		if ( _frame % 4 >= 2 )
			return;

		// UI_HBOX/Toxic on the 1280 × 720 UI canvas (scaled to the screen, set in by an eighth and a tenth), after the
		// 256-wide health picture: "TOXIC CRISIS" in 82 px MingLiU-ExtB, the line below in 39 px.
		var size = Screen.Size;
		var scale = new Vector2( size.x / 1280f, size.y / 720f );
		var origin = new Vector2( size.x / 8f, size.y / 10f ) + new Vector2( 256 * scale.x, 0 );
		var big = new TextRendering.Scope( "TOXIC CRISIS", new Color( 0.658824f, 0.988235f, 0 ), 82 * scale.y, "MingLiU-ExtB" );
		var small = new TextRendering.Scope( "FLUSHING BIOLOGICAL SYSTEMS", new Color( 0.682353f, 0.360784f, 0 ), 39 * scale.y, "MingLiU-ExtB" );
		camera.Hud.DrawText( big, origin, TextFlag.LeftTop );
		camera.Hud.DrawText( small, origin + new Vector2( 0, 83 * scale.y ), TextFlag.LeftTop );
	}
}
