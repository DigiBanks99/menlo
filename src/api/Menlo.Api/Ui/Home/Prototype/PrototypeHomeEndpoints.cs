using Menlo.Api.Ui.Shared;

namespace Menlo.Api.Ui.Home.Prototype;

// PROTOTYPE (#1169), round 2: three variants of the Home dashboard, switchable with ?variant=, on a throwaway route.
// Mapped only where the design gallery is (Development). The data is made up, so it needs no sign-in.
internal static class PrototypeHomeEndpoints
{
    public static IEndpointRouteBuilder MapHomePrototype(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup(ProtoHomeQuery.Path).AllowAnonymous();

        group.MapGet("/", (HttpContext context, string? variant = null, string? view = null, string? state = null, int item = 1) =>
            Render.Page<PrototypeHomePage>(context, ProtoHome.Build(ProtoHomeQuery.From(variant, view, state, item))));
        group.MapGet("/act", (HttpContext context) =>
            new HxResponse().Toast("Prototype: nothing was changed.").NoContent(context));

        return app;
    }
}
