// Turns the night into the morning: the light, the fog and the sky. It is on the object that has the Daylight.
public partial class Dawn : Behaviour
{
    public Vector3 SunColor = new(1, 0.86f, 0.66f);
    public float SunStrength = 1;
    public Vector3 SkyColor = new(0.66f, 0.76f, 0.9f);
    public float SkyStrength = 1;
    public Vector3 Background = new(0.98f, 0.78f, 0.62f);

    private float _speed, _part;
    private Vector3 _sun, _sky, _background;
    private float _sunStrength, _skyStrength;

    // Over some seconds, or at once with 0.
    public void Break(float seconds)
    {
        if (Object.Get<Daylight>() is not { } light) return;
        (_sun, _sky, _background, _sunStrength, _skyStrength) = (light.SunColor, light.SkyColor, Scene.Background, light.SunStrength, light.SkyStrength);
        (_part, _speed) = (0, seconds > 0 ? 1 / seconds : float.PositiveInfinity);
    }

    public override void Update(float seconds)
    {
        if (_speed <= 0 || Object.Get<Daylight>() is not { } light) return;
        _part = MathF.Min(1, _part + _speed * MathF.Max(seconds, 0.001f));
        light.SunColor = Vector3.Lerp(_sun, SunColor, _part);
        light.SunStrength = float.Lerp(_sunStrength, SunStrength, _part);
        light.SkyColor = Vector3.Lerp(_sky, SkyColor, _part);
        light.SkyStrength = float.Lerp(_skyStrength, SkyStrength, _part);
        Scene.Background = Vector3.Lerp(_background, Background, _part);
        if (_part >= 1) _speed = 0;
    }
}
