using Avalonia.Controls;
using AvaloniaRouter.Demo;
using AvaloniaRouter.Demo.ViewModels;
using AvaloniaRouter.Demo.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AvaloniaRouter.Tests;

public sealed partial class ControlTests {
    [Fact]
    public Task ExistingInstancesRemainCallerOwned() => Run(async () => {
        var model = new Model();
        var view = new DisposableView();
        var side = new DisposableView();
        await using (var router = Router.Create(routes => {
            routes.Map("/user/:id").Controller(model).Component(view).Component(side, "side");
            routes.Map("/home").Component<Border>();
        })) {
            Assert.True((await router.PushAsync("/user/42")).Succeeded);
            Assert.Same(view, router.GetView());
            Assert.Same(side, router.GetView(outlet: "side"));
            Assert.Same(model, view.DataContext);
            Assert.Equal(42, model.Id);
            await router.PushAsync("/home");
            Assert.True((await router.BackAsync()).Succeeded);
        }
        Assert.Equal(0, model.Disposals);
        Assert.Equal(0, view.Disposals);
        Assert.Equal(0, side.Disposals);
    });

    [Fact]
    public Task FactoriesBuildAndReleaseModelsAndViews() => Run(async () => {
        await using var router = Router.Create(routes => {
            routes.Map("/simple").Controller(() => new RegisteredModel()).Component(() => new DisposableView());
            routes.Map("/detail/:id").Controller(context => new InjectedModel(context.Router))
                .Component(context => new TextBlock { Text = context.Route.Params["id"] })
                .Component(() => new Border(), "tools");
            routes.Map("/async").ControllerAsync(context => Task.FromResult(new InjectedModel(context.Router)))
                .ComponentAsync(_ => Task.FromResult(new Button()));
        });
        Assert.True((await router.PushAsync("/simple")).Succeeded);
        var view = Assert.IsType<DisposableView>(router.GetView());
        var model = Assert.IsType<RegisteredModel>(view.DataContext);
        Assert.True((await router.PushAsync("/detail/21")).Succeeded);
        Assert.Equal(1, model.Disposals);
        Assert.Equal(1, view.Disposals);
        Assert.Equal("21", Assert.IsType<TextBlock>(router.GetView()).Text);
        Assert.IsType<Border>(router.GetView(outlet: "tools"));
        var injected = Assert.IsType<InjectedModel>(router.GetView()?.DataContext);
        Assert.Same(router, injected.Router);
        Assert.True((await router.PushAsync("/async")).Succeeded);
        Assert.Equal(1, injected.Disposals);
        Assert.IsType<Button>(router.GetView());
        Assert.Same(router, Assert.IsType<InjectedModel>(router.GetView()?.DataContext).Router);
    });

    [Fact]
    public Task ContainerOwnsBothRegisteredControllerAndComponent() => Run(async () => {
        var services = new ServiceCollection();
        services.AddScoped<DisposableView>();
        services.AddScoped<RegisteredModel>();
        services.AddAvaloniaRouter(routes => {
            routes.Map("/a").Controller<RegisteredModel>().Component<DisposableView>();
            routes.Map("/b").Component<Border>();
        });
        await using var provider = services.BuildServiceProvider();
        DisposableView view;
        RegisteredModel model;
        await using (var scope = provider.CreateAsyncScope()) {
            var router = scope.ServiceProvider.GetRequiredService<IRouter>();
            Assert.True((await router.PushAsync("/a")).Succeeded);
            view = scope.ServiceProvider.GetRequiredService<DisposableView>();
            model = scope.ServiceProvider.GetRequiredService<RegisteredModel>();
            Assert.Same(view, router.GetView());
            Assert.Same(model, view.DataContext);
            await router.PushAsync("/b");
            Assert.Equal(0, view.Disposals);
            Assert.Equal(0, model.Disposals);
        }
        Assert.Equal(1, view.Disposals);
        Assert.Equal(1, model.Disposals);
    });

    [Fact]
    public Task KeyedServicesKeepTheirKeysAndScopeAcrossPreloadAndNavigation() => Run(async () => {
        var services = new ServiceCollection();
        services.AddKeyedScoped<Profile>("editor");
        services.AddKeyedScoped<InjectedChild>(7);
        services.AddKeyedScoped<DisposableView>("main");
        services.AddKeyedScoped<DisposableView>("tools");
        services.AddScoped<Profile>();
        services.AddScoped<DisposableView>();
        services.AddAvaloniaRouter(routes => {
            routes.Map("/edit/:id").Controller<Profile>(key: "editor")
                .AssignChildController<InjectedChild>((vm, child) => vm.Child = child, key: 7)
                .KeyedComponent<DisposableView>("main")
                .KeyedComponent<DisposableView>("tools", outlet: "sidebar")
                .Outlet("extra", outlet => outlet.Controller<Profile>().Component<DisposableView>());
            routes.Map("/other").Component(() => new Border());
        }, requireRegistration: true);
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        Profile model;
        DisposableView view;
        await using (var scope = provider.CreateAsyncScope()) {
            var sp = scope.ServiceProvider;
            var router = sp.GetRequiredService<IRouter>();
            Assert.Same(router, sp.GetRequiredService<IRouteNavigator>());
            Assert.Same(router, sp.GetRequiredService<IRouteTable>());
            Assert.Same(router, sp.GetRequiredService<IRouteGuards>());
            await router.PreloadAsync("/edit/42");
            Assert.True((await router.Push("/edit/42")).Succeeded);
            model = sp.GetRequiredKeyedService<Profile>("editor");
            view = sp.GetRequiredKeyedService<DisposableView>("main");
            Assert.Same(view, router.GetView());
            Assert.Same(model, view.DataContext);
            Assert.Same(sp.GetRequiredKeyedService<InjectedChild>(7), model.Child);
            Assert.Equal(42, model.Child.Id);
            Assert.Same(sp.GetRequiredKeyedService<DisposableView>("tools"), router.GetView(outlet: "sidebar"));
            Assert.Same(sp.GetRequiredService<DisposableView>(), router.GetView(outlet: "extra"));
            Assert.Same(sp.GetRequiredService<Profile>(), router.GetView(outlet: "extra")?.DataContext);
            Assert.True((await router.Push("/other")).Succeeded);
            Assert.Equal(0, view.Disposals);
            Assert.Equal(0, model.Disposals);
            Assert.Equal(0, model.Child.Disposals);
        }
        Assert.Equal(1, view.Disposals);
        Assert.Equal(1, model.Disposals);
        Assert.Equal(1, model.Child.Disposals);
    });

    [Fact]
    public Task MissingKeysNeverFallBackToOrdinaryServicesOrConstructors() => Run(async () => {
        var services = new ServiceCollection();
        services.AddTransient<Profile>();
        services.AddTransient<Border>();
        services.AddAvaloniaRouter(routes => {
            routes.Map("/ok").Controller<Profile>().Component<Border>();
            routes.Map("/model").Controller<Profile>(key: "missing").Component<Border>();
            routes.Map("/view").Controller<Profile>().Component<Border>(key: "missing");
        });
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var router = scope.ServiceProvider.GetRequiredService<IRouter>();
        Assert.True((await router.Push("/ok")).Succeeded);
        var original = router.GetView();
        foreach (var path in new[] { "/model", "/view" }) {
            var result = await router.Push(path);
            Assert.Equal(NavigationStatus.Error, result.Status);
            Assert.IsType<InvalidOperationException>(result.Error);
            Assert.Same(original, router.GetView());
            Assert.Equal(1, router.History.Count);
            await Assert.ThrowsAsync<InvalidOperationException>(() => router.PreloadAsync(path));
        }
        await using var standalone = Router.Create(b => b.Map("/").Component<Border>(key: "missing"));
        Assert.IsType<NotSupportedException>((await standalone.Push("/")).Error);
    });

    [Fact]
    public Task CompositeModelsFollowParametersGuardsAndDisposal() => Run(async () => {
        await using var router = Router.Create(routes => {
            routes.Map("/profile/:id").Controller<Profile>().Component<Border>().Name("Profile")
                .AssignChildController<Model>((vm, child) => vm.Details = child)
                .AssignChildController<InjectedChild>((vm, child) => vm.Child = child);
            routes.Map("/other").Component<Border>();
        });
        await router.PushAsync("/profile/5?tab=notes");
        var profile = Assert.IsType<Profile>(router.GetView()?.DataContext);
        Assert.Equal(5, profile.Id);
        Assert.Equal(5, profile.Details.Id);
        Assert.Equal("notes", profile.Details.Tab);
        Assert.Equal(5, profile.Child.Id);
        await router.PushAsync("/profile/6");
        Assert.Equal(6, profile.Child.Id);
        Assert.Equal(6, profile.Details.Id);
        Assert.Equal(1, profile.Details.Updates);
        profile.Details.BlockExit = true;
        Assert.Equal(NavigationStatus.Cancelled, (await router.PushAsync("/other")).Status);
        Assert.Equal(0, profile.Child.Disposals);
        profile.Details.BlockExit = false;
        await router.PushAsync("/other");
        Assert.Equal(1, profile.Disposals);
        Assert.Equal(1, profile.Details.Disposals);
        Assert.Equal(1, profile.Child.Disposals);
    });

    [Fact]
    public Task DemoComposesShortcutsAndSharesHistoryViewType() => Run(async () => {
        await using var provider = DemoServices.BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var model = scope.ServiceProvider.GetRequiredService<MainViewModel>();
        var router = model.Router;
        await router.PushAsync("/home?user=1002&project=101");
        var home = Assert.IsType<HomeViewModel>(router.GetView()?.DataContext);
        Assert.Equal(1002, home.Users.UserId);
        Assert.Equal("101", home.Projects.Tasks.Params["projectId"]);
        await home.Users.OpenUserCommand.ExecuteAsync(null);
        Assert.Equal("/user/1002", router.CurrentRoute.Path);
        await router.PushAsync("/user/1002/activity/logins");
        var login = Assert.IsType<ActivityHistoryView>(router.GetView(2));
        Assert.Equal("login-list", router.CurrentRoute.Matched[^1].ComponentKey);
        Assert.Equal("login-history", router.CurrentRoute.Matched[^1].ControllerKey);
        Assert.Equal(1002, Assert.IsType<LoginHistoryViewModel>(login.DataContext).UserId);
        await router.PushAsync("/user/1002/activity/changes");
        var change = Assert.IsType<ActivityHistoryView>(router.GetView(2));
        Assert.Equal(1002, Assert.IsType<ChangeHistoryViewModel>(change.DataContext).UserId);
    });

    public sealed class Profile : RegisteredModel {
        [RouteParam("id")] public int Id { get; set; }
        public Model Details { get; set; } = null!;
        public InjectedChild Child { get; set; } = null!;
    }

    public sealed class InjectedChild : RegisteredModel {
        [RouteParam("id")] public int Id { get; set; }
    }
}
