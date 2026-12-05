//Copyright (c) 2025 Denys Dragunov, dragunovdenis@gmail.com
//Permission is hereby granted, free of charge, to any person obtaining a copy
//of this software and associated documentation files(the "Software"), to deal
//in the Software without restriction, including without limitation the rights
//to use, copy, modify, merge, publish, distribute, sublicense, and /or sell
//copies of the Software, and to permit persons to whom the Software is furnished
//to do so, subject to the following conditions :

//The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

//THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
//INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
//PARTICULAR PURPOSE AND NONINFRINGEMENT.IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT
//HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
//OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
//SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

#pragma once
#include <string>
#include "NeuralNet/DataContext.h"
#include "NeuralNet/MNet.h"

namespace BAnalyzerNative
{
	/// <summary>
	/// A wrapper for an instance of MNet.
	/// </summary>
	class RNN
	{
		DeepLearning::MNet<DeepLearning::CpuDC> _net{};
		DeepLearning::MNet<DeepLearning::CpuDC>::Context _context{};
		int _plain_input_size{ -1 };
		int _plain_output_size{ -1 };

		/// <summary>
		/// Default constructor (used by deserialization).
		/// </summary>
		RNN() = default;

		/// <summary>
		/// Allocates the context and evaluates the "plain" input and output sizes of the net.
		/// </summary>
		void init_auxiliary_data();

		/// <summary>
		/// Evaluates the net at the given <paramref name="input"/> (that must contain exactly
		/// "plain input size" elements) and writes the result to <paramref name="output"/>
		/// (that must be able to accommodate "plain output size" elements).
		/// </summary>
		void evaluate_raw(const double* input, double* output) const;

	public:

		/// <summary>
		/// Constructor.
		/// </summary>
		/// <param name="time_depth">Recursive depth the RNN. Constant for all the level (in the current implementation)</param>
		/// <param name="layer_item_sizes_count">Number of items in the array <paramref name="layer_item_sizes"/> </param>
		/// <param name="layer_item_sizes">An array containing linear sizes of time-point input items for each layer as wel as the
		/// size of time-point output item for the last layer at the end of the array.</param>
		RNN(const int time_depth, const int layer_item_sizes_count, const int* layer_item_sizes);

		/// <summary>
		/// Constructor.
		/// </summary>
		/// <param name="time_depth">Recursion depth of the RNN (the same for all the layers in the current implementation).</param>
		/// <param name="layer_item_sizes_count">Number of items in the array <paramref name="layer_item_sizes"/>.</param>
		/// <param name="layer_item_sizes">An array containing linear sizes of time-point input items for each layer as well as the
		/// size of time-point output item for the last layer at the end of the array.</param>
		/// <param name="activation_ids">Activation function identifiers (see "DeepLearning::ActivationFunctionId"),
		/// one per actual layer, i.e., "layer_item_sizes_count - 1" items. If null, all the layers use "SIGMOID".</param>
		/// <param name="gradient_clip">Gradient clipping threshold of the layers (non-positive value disables clipping).</param>
		/// <param name="rec_weight_scale">Scaling factor applied to the initial recurrent weights of the layers.</param>
		/// <param name="seed">Seed of the random generator used to initialize the weights.</param>
		/// <param name="use_seed">If "false", <paramref name="seed"/> is ignored and a random seed is used.</param>
		RNN(const int time_depth, const int layer_item_sizes_count, const int* layer_item_sizes,
			const int* activation_ids, const double gradient_clip, const double rec_weight_scale,
			const unsigned int seed, const bool use_seed);

		/// <summary>
		/// Evaluates net at the given <paramref name="input"/> and stores the
		/// result into the given <paramref name="output"/> container.
		/// </summary>
		/// <param name="size">Size of the <paramref name="input"/> </param>
		/// <param name="input">Input</param>
		/// <param name="output">Container to store the result.</param>
		void evaluate(const int size, const double* input, DeepLearning::LazyVector<double>& output) const;

		/// <summary>
		/// Evaluates the net at each of the <paramref name="sample_count"/> inputs that are
		/// stored one after another in <paramref name="input"/> and writes the corresponding
		/// outputs one after another to <paramref name="output"/>.
		/// </summary>
		/// <param name="sample_count">Number of samples to evaluate.</param>
		/// <param name="in_size">Number of elements in <paramref name="input"/>.</param>
		/// <param name="input">Input samples.</param>
		/// <param name="out_size">Number of elements that <paramref name="output"/> can accommodate.</param>
		/// <param name="output">Output buffer.</param>
		void evaluate_batch(const int sample_count, const int in_size, const double* input,
			const int out_size, double* output) const;

		/// <summary>
		/// Performs a single-batch training iteration based on the given set of input-reference data.
		/// </summary>
		/// <param name="in_aggregate_size">Total number of elements in <paramref name="input_aggregate"/> array.</param>
		/// <param name="input_aggregate">Array of input data.</param>
		/// <param name="ref_aggregate_size">Total number of elements in <paramref name="reference_aggregate"/> array.</param>
		/// <param name="reference_aggregate">Array of reference data.</param>
		/// <param name="learning_rate">Factor determining aggressiveness of the training.</param>
		void train(const int in_aggregate_size, const double* input_aggregate, const int ref_aggregate_size,
			const double* reference_aggregate, const double learning_rate);

		/// <summary>
		/// Performs a single-batch training iteration based on the given set of input-reference data.
		/// </summary>
		/// <param name="in_aggregate_size">Total number of elements in <paramref name="input_aggregate"/> array.</param>
		/// <param name="input_aggregate">Array of input data.</param>
		/// <param name="ref_aggregate_size">Total number of elements in <paramref name="reference_aggregate"/> array.</param>
		/// <param name="reference_aggregate">Array of reference data.</param>
		/// <param name="learning_rate">Factor determining aggressiveness of the training.</param>
		/// <param name="reg_factor">L2 regularization factor.</param>
		/// <param name="cost_function_id">Identifier of the cost function (see "DeepLearning::CostFunctionId").</param>
		void train(const int in_aggregate_size, const double* input_aggregate, const int ref_aggregate_size,
			const double* reference_aggregate, const double learning_rate, const double reg_factor,
			const int cost_function_id);

		/// <summary>
		/// Returns the net serialized in the message-pack format.
		/// </summary>
		std::string serialize() const;

		/// <summary>
		/// Returns an instance of the net deserialized from the given message-pack data.
		/// The caller takes ownership of the returned instance.
		/// </summary>
		static RNN* deserialize(const int size, const char* data);

		/// <summary>
		/// Returns input size of the net.
		/// </summary>
		DeepLearning::Index4d in_size() const;

		/// <summary>
		/// Returns output size of the net.
		/// </summary>
		DeepLearning::Index4d out_size() const;

		/// <summary>
		/// Returns number of layers constituting the net.
		/// </summary>
		int layer_count() const;
	};
}
