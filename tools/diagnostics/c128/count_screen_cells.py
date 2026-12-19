"""Count consecutive filled VDC text cells in a cropped screenshot."""

import argparse
from PIL import Image, ImageStat


def count_cells(image, left, top, width, height, columns, rows, tolerance):
    image = image.convert("L")

    def mean(column, row):
        box = (round(left + column * width / columns),
               round(top + row * height / rows),
               round(left + (column + 1) * width / columns),
               round(top + (row + 1) * height / rows))
        return ImageStat.Stat(image.crop(box)).mean[0]

    reference = mean(0, 0)
    if reference == 0:
        raise ValueError("The first cell must contain the fill pattern")
    for row in range(rows):
        for column in range(columns):
            if abs(mean(column, row) - reference) > reference * tolerance:
                return row * columns + column
    return rows * columns


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("image")
    parser.add_argument("--grid", nargs=6, type=int, required=True,
                        metavar=("LEFT", "TOP", "WIDTH", "HEIGHT", "COLS", "ROWS"))
    parser.add_argument("--tolerance", type=float, default=0.3)
    args = parser.parse_args()
    with Image.open(args.image) as image:
        print(count_cells(image, *args.grid, args.tolerance))
