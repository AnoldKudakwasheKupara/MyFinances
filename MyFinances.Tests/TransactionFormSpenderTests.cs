using MyFinances.Entities;
using MyFinances.ViewModels;
using Xunit;

namespace MyFinances.Tests
{
    /// <summary>The "Who spent it" chips on the entry form: a picked person, or a name typed under New to be added on save.</summary>
    public class TransactionFormSpenderTests
    {
        [Fact]
        public void A_picked_person_is_passed_on_by_id()
        {
            var input = new TransactionFormViewModel { Type = TransactionType.Expense, SpenderId = 7 }.ToInput();

            Assert.Equal(7, input.SpenderId);
            Assert.Null(input.Spender);
        }

        [Fact]
        public void A_typed_name_is_passed_on_by_name_and_wins_over_the_pick()
        {
            var input = new TransactionFormViewModel { Type = TransactionType.Expense, SpenderId = 7, SpenderName = "Tendai" }.ToInput();

            Assert.Null(input.SpenderId);
            Assert.Equal("Tendai", input.Spender);
        }

        [Fact]
        public void A_blank_typed_name_keeps_the_pick()
        {
            var input = new TransactionFormViewModel { Type = TransactionType.Expense, SpenderId = 7, SpenderName = "   " }.ToInput();

            Assert.Equal(7, input.SpenderId);
        }

        [Theory]
        [InlineData(TransactionType.Income)]
        [InlineData(TransactionType.Transfer)]
        public void Only_expenses_carry_a_spender(TransactionType type)
        {
            var input = new TransactionFormViewModel { Type = type, SpenderId = 7, SpenderName = "Tendai" }.ToInput();

            Assert.Null(input.SpenderId);
            Assert.Null(input.Spender);
        }
    }
}
