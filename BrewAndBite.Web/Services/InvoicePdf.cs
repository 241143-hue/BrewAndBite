using BrewAndBite.Web.Models;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace BrewAndBite.Web.Services;

public static class InvoicePdf
{
    private const int Left=48;
    private const int Right=547;
    private const int Bottom=780;
    private const int LineHeight=15;
    private static readonly XBrush Espresso=new XSolidBrush(XColor.FromArgb(43,29,24));
    private static readonly XBrush Brown=new XSolidBrush(XColor.FromArgb(95,70,55));
    private static readonly XPen Divider=new(XColor.FromArgb(229,216,202));

    static InvoicePdf() => GlobalFontSettings.FontResolver=new NotoResolver();

    public static byte[] Create(OrderDetail detail,CafeSettings cafe)
    {
        using var document=new PdfDocument();
        document.Info.Title=$"Invoice {detail.Order.Number}";
        document.Info.Author=cafe.Name;
        using(var layout=new Layout(document,detail.Order.Number))
        {
            layout.Start();
            layout.Line(cafe.Name,layout.Bold);
            layout.Line($"Invoice {detail.Order.Number}",layout.Title);
            layout.Line($"Order {detail.Order.Number}  |  Issued {detail.InvoicedAt:yyyy-MM-dd HH:mm} UTC",layout.Regular);
            layout.Line($"Payment: {detail.Order.Method} / {detail.Order.PaymentStatus}",layout.Regular);
            layout.Space(12);
            layout.Line("Bill to",layout.Bold);
            layout.Line(detail.Order.Name,layout.Regular);
            layout.Line(detail.Order.Email,layout.Regular);
            layout.Line(detail.Order.Phone,layout.Regular);
            layout.Line(detail.Order.Address,layout.Regular);
            layout.Space(8);
            layout.Line("Issued by",layout.Bold);
            layout.Line(cafe.Name,layout.Regular);
            layout.Line(cafe.Address,layout.Regular);
            layout.Line(cafe.Email,layout.Regular);
            layout.Line(cafe.Phone,layout.Regular);
            layout.Space(20);
            layout.Items(detail.Items);
            layout.Totals(detail.Order);
        }

        using var stream=new MemoryStream();
        document.Save(stream,false);
        return stream.ToArray();
    }

    private sealed class Layout(PdfDocument document,string number) : IDisposable
    {
        private XGraphics graphics=default!;
        private int top;
        public XFont Regular {get;}=new("Noto Sans",10,XFontStyleEx.Regular);
        public XFont Bold {get;}=new("Noto Sans",10,XFontStyleEx.Bold);
        public XFont Title {get;}=new("Noto Sans",23,XFontStyleEx.Bold);

        public void Start()
        {
            graphics?.Dispose();
            var page=document.AddPage();
            page.Size=PdfSharp.PageSize.A4;
            graphics=XGraphics.FromPdfPage(page);
            top=46;
            if(document.PageCount>1)
            {
                Line($"Invoice {number}",Bold);
                Space(8);
            }
        }

        public void Space(int amount) => top+=amount;

        public void Line(string text,XFont font)
        {
            foreach(var line in Wrap(text,font,Right-Left))
            {
                if(top+font.Height+5>Bottom) Start();
                graphics.DrawString(line,font,Espresso,Left,top+font.Height);
                top+=font.Height+4;
            }
        }

        public void Items(IReadOnlyList<OrderItem> items)
        {
            if(top+40>Bottom) Start();
            TableHeader();
            foreach(var item in items)
            {
                var lines=Wrap(item.Name,Regular,250);
                var height=Math.Max(LineHeight,lines.Count*LineHeight)+8;
                if(top+height>Bottom)
                {
                    Start();
                    TableHeader();
                }
                for(var i=0;i<lines.Count;i++)
                    graphics.DrawString(lines[i],Regular,Espresso,Left,top+12+i*LineHeight);
                RightAligned(item.Quantity.ToString(),350,top+12,Regular);
                RightAligned(CafeRules.Money(item.Price),448,top+12,Regular);
                RightAligned(CafeRules.Money(item.Price*item.Quantity),Right,top+12,Regular);
                top+=height;
                graphics.DrawLine(Divider,Left,top-3,Right,top-3);
            }
        }

        public void Totals(OrderRow row)
        {
            if(top+115>Bottom) Start();
            Space(12);
            TotalLine("Subtotal",row.Subtotal,Regular);
            TotalLine("Tax",row.Tax,Regular);
            TotalLine("Discount",-row.Discount,Regular);
            TotalLine("Total (USD)",row.Total,Bold);
        }

        private void TableHeader()
        {
            graphics.DrawString("Item",Bold,Espresso,Left,top+12);
            RightAligned("Qty",350,top+12,Bold);
            RightAligned("Unit price",448,top+12,Bold);
            RightAligned("Amount",Right,top+12,Bold);
            top+=23;
            graphics.DrawLine(Divider,Left,top-4,Right,top-4);
        }

        private void TotalLine(string label,decimal value,XFont font)
        {
            graphics.DrawString(label,font,Brown,392,top+12);
            RightAligned(CafeRules.Money(value),Right,top+12,font);
            top+=22;
        }

        private void RightAligned(string text,int right,int baseline,XFont font) =>
            graphics.DrawString(text,font,Espresso,right-graphics.MeasureString(text,font).Width,baseline);

        private List<string> Wrap(string text,XFont font,int width)
        {
            var result=new List<string>();
            foreach(var paragraph in text.Replace("\r","").Split('\n',StringSplitOptions.RemoveEmptyEntries))
            {
                var remaining=paragraph.Trim();
                while(remaining.Length>0)
                {
                    if(graphics.MeasureString(remaining,font).Width<=width) {result.Add(remaining);break;}
                    var count=1;
                    while(count<remaining.Length && graphics.MeasureString(remaining[..(count+1)],font).Width<=width) count++;
                    var boundary=remaining.LastIndexOf(' ',count);
                    if(boundary>0) count=boundary;
                    else if(char.IsHighSurrogate(remaining[count-1]) && char.IsLowSurrogate(remaining[count])) count--;
                    result.Add(remaining[..count]);
                    remaining=remaining[count..].TrimStart();
                }
            }
            return result;
        }

        public void Dispose() => graphics?.Dispose();
    }

    private sealed class NotoResolver : IFontResolver
    {
        public FontResolverInfo ResolveTypeface(string familyName,bool bold,bool italic) =>
            new(bold?"NotoSans-Bold":"NotoSans-Regular",false,italic);

        public byte[] GetFont(string faceName)
        {
            using var source=typeof(InvoicePdf).Assembly.GetManifestResourceStream($"BrewAndBite.Web.Resources.Fonts.{faceName}.ttf")
                ?? throw new InvalidOperationException("The embedded invoice font was not found.");
            using var buffer=new MemoryStream();
            source.CopyTo(buffer);
            return buffer.ToArray();
        }
    }
}
