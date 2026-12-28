using Api.Features.Stock;
using Api.Shared.Database;
using Xunit;

namespace Api.Tests;

public class RotacionAbcTests
{
    [Fact]
    public void Abc_por_unidades_y_salidas_separa_historial_insuficiente()
    {
        var p=new PlanAbc();
        ResultadoAbc[] filas=[
            new(){Unidades=80,Salidas=2},new(){Unidades=15,Salidas=3},
            new(){Unidades=5,Salidas=95},new(){Unidades=200,Salidas=1},new()];
        RotacionAbc.Clasificar(filas,p);
        Assert.Equal(new string?[]{"A","B","C",null,null},filas.Select(f=>f.Clase));
        p.Metrica="Salidas";
        RotacionAbc.Clasificar(filas,p);
        Assert.Equal("A",filas[2].Clase);
        Assert.Equal("C",filas[0].Clase);
    }

    [Fact]
    public void Abc_dos_variantes_en_el_mismo_pedido_cuentan_una_salida_por_sku()
    {
        var pedido=Guid.NewGuid();
        Assert.Equal(3,RotacionAbc.FrecuenciaSku([pedido,pedido,Guid.NewGuid()],1));
    }

    [Fact]
    public void Abc_empates_umbral_y_periodicidad()
    {
        var p=new PlanAbc {Calculado=DateTimeOffset.UtcNow,HastaA=50};
        ResultadoAbc[] filas=[new(){Unidades=1,Salidas=2},new(){Unidades=1,Salidas=2}];
        RotacionAbc.Clasificar(filas,p);
        Assert.All(filas,x=>Assert.Equal("A",x.Clase));
        Assert.False(RotacionAbc.Vencido(p,p.Calculado.Value.AddYears(1)));
        p.CadaDias=7;
        Assert.False(RotacionAbc.Vencido(p,p.Calculado.Value.AddDays(6)));
        Assert.True(RotacionAbc.Vencido(p,p.Calculado.Value.AddDays(7)));
        p.HastaB=50;
        Assert.False(RotacionAbc.Valido(p));
    }
}
