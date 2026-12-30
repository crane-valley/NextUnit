namespace ClassLibrary.Sample;

public class Calculator
{
    public double Add(double a, double b) => a + b;

    public double Subtract(double a, double b) => a - b;

    public double Multiply(double a, double b) => a * b;

    public double Divide(double a, double b)
    {
        if (b.Equals(0d))
        {
            throw new DivideByZeroException("Cannot divide by zero");
        }

        return a / b;
    }

    public double Power(double baseNumber, double exponent) => Math.Pow(baseNumber, exponent);

    public double SquareRoot(double number)
    {
        if (number < 0)
        {
            throw new ArgumentException(
                "Cannot calculate square root of negative number",
                nameof(number));
        }

        return Math.Sqrt(number);
    }
}
