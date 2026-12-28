using EPiServer.Framework.DataAnnotations;
using EPiServer.Web.Mvc;
using Microsoft.AspNetCore.Mvc;

namespace Alloy;

public class StartPageController : PageController<StartPage>
{
    public ViewResult Index(StartPage currentPage) => View(currentPage);
}

public class NewsPageController : PageController<NewsPage>
{
    public ViewResult Index(NewsPage currentPage) => View(currentPage);
}

[TemplateDescriptor(Inherited = true)]
public class StandardPageController : PageController<StandardPage>
{
    public ViewResult Index(StandardPage currentPage) => View(currentPage);
}

public class EditorialBlockViewComponent : BlockComponent<EditorialBlock>
{
    protected override IViewComponentResult InvokeComponent(EditorialBlock currentBlock) => View(currentBlock);
}
