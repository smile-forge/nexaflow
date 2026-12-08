using Avalonia.OpenGL;

namespace Nexaflow.Features.Model3D.Rendering;

/// <summary>
/// The stage's one shader program, written once and headed for the context it runs on: GLSL ES 3.00 for OpenGL ES (ANGLE), GLSL 3.30 for
/// desktop OpenGL. It has three modes. Lit shades a mesh in its colour by the camera's two lights over an ambient floor, on whichever
/// face the eye sees. Textured multiplies that colour by the mesh's picture. Flat paints the colour as it is, which is what the
/// wireframe's edges are drawn with.
/// </summary>
internal static class StageShaders
{
    public const int PositionAt = 0, NormalAt = 1, TexCoordAt = 2;
    public const int LitMode = 0, TexturedMode = 1, FlatMode = 2;

    public static string Vertex(GlVersion version) => Header(version) + """
        in vec3 aPosition;
        in vec3 aNormal;
        in vec2 aTexCoord;

        uniform mat4 uViewProjection;

        out vec3 vNormal;
        out vec3 vWorld;
        out vec2 vTexCoord;

        void main()
        {
            vNormal = aNormal;
            vWorld = aPosition;
            vTexCoord = aTexCoord;
            gl_Position = uViewProjection * vec4(aPosition, 1.0);
        }
        """;

    public static string Fragment(GlVersion version) => Header(version) + """
        in vec3 vNormal;
        in vec3 vWorld;
        in vec2 vTexCoord;

        uniform vec4 uColour;
        uniform int uMode;
        uniform sampler2D uPicture;
        uniform vec3 uEye;
        uniform vec3 uKey;
        uniform vec3 uFill;

        out vec4 fragColour;

        void main()
        {
            if (uMode == 2)
            {
                fragColour = uColour;
                return;
            }

            // Both faces are lit: the normal is turned to whichever side the eye is on.
            vec3 normal = normalize(vNormal);
            if (dot(normal, uEye - vWorld) < 0.0) normal = -normal;

            float light = 0.30 + 0.60 * max(dot(normal, uKey), 0.0) + 0.25 * max(dot(normal, uFill), 0.0);
            vec3 base = uColour.rgb;
            if (uMode == 1) base *= texture(uPicture, vTexCoord).rgb;
            fragColour = vec4(min(base * light, vec3(1.0)), 1.0);
        }
        """;

    private static string Header(GlVersion version) => version.Type == GlProfileType.OpenGLES
        ? "#version 300 es\nprecision highp float;\nprecision highp int;\n"
        : "#version 330 core\n";
}
