using Menlo.Api.Ui.Shared;

namespace Menlo.Api.Ui.Home.Prototype;

// PROTOTYPE (#1169), round 3: one variant of the Home dashboard, on a throwaway route.
// Mapped only where the design gallery is (Development). The data is made up, so it needs no sign-in.
internal static class PrototypeHomeEndpoints
{
    public static IEndpointRouteBuilder MapHomePrototype(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup(ProtoHomeQuery.Path).AllowAnonymous();

        group.MapGet("/", (HttpContext context, string? variant = null, string? view = null, string? state = null, int item = 1, bool all = false) =>
            Render.Page<PrototypeHomePage>(context, ProtoHome.Build(ProtoHomeQuery.From(variant, view, state, item, all))));
        group.MapGet("/act", (HttpContext context) =>
            new HxResponse().Toast("Prototype: nothing was changed.").NoContent(context));

        return app;
    }
}
