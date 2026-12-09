// A select of account options ({ key, value } items from platformWebApp.accountOptions). A value that is not among the
// items, or no items at all, shows the value itself: the field still shows what the account has.
angular.module('platformWebApp')
    .directive('vaAccountOptionSelect', function () {
        return {
            restrict: 'E',
            templateUrl: '$(Platform)/Scripts/app/security/directives/account-option-select.tpl.html',
            replace: true,
            require: 'ngModel',
            scope: {
                items: '=',
                label: '=?',
                placeholder: '=?',
                disabled: '=?',
                allowClear: '@?'
            },
            link: function (scope, element, attrs, ngModelController) {
                // ui-select writes to an object property of this scope; the value goes to the model through ngModel
                scope.context = { value: null };

                scope.$watch('context.value', function (newValue, oldValue) {
                    if (newValue !== oldValue && newValue !== ngModelController.$viewValue) {
                        ngModelController.$setViewValue(newValue);
                    }
                });

                ngModelController.$render = function () {
                    scope.context.value = ngModelController.$viewValue;
                };
            }
        };
    });
