"""Check a collinear length chain. No CAD access or file changes."""
import argparse
from decimal import Decimal, InvalidOperation, localcontext


def number(s):
    try:
        value = Decimal(s)
    except InvalidOperation as exc:
        raise argparse.ArgumentTypeError("请输入十进制毫米数") from exc
    if not value.is_finite() or (value and abs(value.adjusted()) > 100):
        raise argparse.ArgumentTypeError("需要有限且在工程计算范围内的长度")
    return value


def main():
    parser = argparse.ArgumentParser(
        description="核对共轴端面尺寸链，单位 mm。按输入值严格比较，不作公差判定。"
    )
    for key, help_text in (("outer", "外件长"), ("inner", "内件长"),
                           ("start", "起端边距"), ("end", "末端边距")):
        parser.add_argument(key, type=number, help=help_text)
    a = parser.parse_args()
    if min(a.outer, a.inner) <= 0:
        parser.error("外长和内长必须为正数")
    with localcontext() as ctx:
        ctx.prec = 210 + max(len(x.as_tuple().digits) for x in vars(a).values())
        needed = a.outer - a.start - a.end
        residual = needed - a.inner
        center = (a.start - a.end) / 2
        print(f"闭合差 {residual:f} mm")
        print(f"固定外长和两端时所需内长 {needed:f} mm")
        print(f"按目标边距推算的中心偏移 {center:f} mm（正向指向末端）")
        if needed <= 0:
            print("目标边距未给内件留出正长度，请复核。")
            return 1
        if min(a.start, a.end) < 0:
            print("存在外伸，请核对有符号边距及避让空间。")
        if residual:
            print("按输入值不闭合，平移不能同时满足两端。请核对基准、舍入和控制尺寸。")
            return 1
        print("输入值闭合。仍需独立测量 CAD 几何，并单独核查公差。")
        return 0


if __name__ == "__main__":
    raise SystemExit(main())
